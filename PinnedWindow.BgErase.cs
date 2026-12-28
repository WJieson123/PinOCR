using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Point = System.Windows.Point;

namespace PinOCR
{
    /// <summary>
    /// 背景擦（把像素擦成透明）+ 透明贴图的支持代码。
    ///
    /// 贴图窗口本来就是 AllowsTransparency + Background=Transparent，所以：
    ///  · 透明 PNG 贴进来时，透明处直接透出桌面，不需要额外处理；
    ///  · 用「背擦」把图片的边缘/背景抹成 alpha=0，就等于把矩形贴图裁成异形；
    ///  · 抹出来的透明处默认"点得穿"（WM_NCHITTEST 返回 HTTRANSPARENT），
    ///    这样异形贴图下面的窗口照样能点；整张图都擦没了就自动恢复成可点，免得关不掉。
    /// </summary>
    public partial class PinnedWindow
    {
        private const int WM_NCHITTEST = 0x0084;
        private const int HTTRANSPARENT = -1;
        private const byte HitAlphaThreshold = 8;

        private int[] _pixels;              // 0xAARRGGBB，行主序；第一次擦的时候才建
        private WriteableBitmap _pixelBitmap;
        private int _pxWidth;
        private int _pxHeight;

        private double _eraseSize = 30;       // 背景擦笔头直径（原图像素）
        private bool _erasingStroke;
        private Point _eraseLast;
        private bool _hasOpaquePixel = true;  // 整图全透明后就不再让点击穿透，否则贴图关不掉
        private readonly List<EraseOp> _eraseOps = new List<EraseOp>();
        private EraseOp _strokeOp;

        /// <summary>一次背景擦笔画的撤销数据：只存被改动的像素和它的原值。</summary>
        private sealed class EraseOp
        {
            public readonly List<int> Index = new List<int>();
            public readonly List<int> Old = new List<int>();
            public Int32Rect Rect;
            public bool HasRect;

            public void Note(Int32Rect r)
            {
                if (r.Width <= 0 || r.Height <= 0)
                    return;

                if (!HasRect)
                {
                    Rect = r;
                    HasRect = true;
                    return;
                }

                var x0 = Math.Min(Rect.X, r.X);
                var y0 = Math.Min(Rect.Y, r.Y);
                var x1 = Math.Max(Rect.X + Rect.Width, r.X + r.Width);
                var y1 = Math.Max(Rect.Y + Rect.Height, r.Y + r.Height);
                Rect = new Int32Rect(x0, y0, x1 - x0, y1 - y0);
            }
        }

        private double EraseRadius => Math.Max(2.0, _eraseSize / 2.0);

        /// <summary>把源图变成可改的像素数组；之后 PinImage 显示的就是这张可写位图。</summary>
        private bool EnsureEditablePixels()
        {
            if (_pixelBitmap != null)
                return true;

            var source = ScreenCapture.Normalize(_source);
            var width = source.PixelWidth;
            var height = source.PixelHeight;
            if (width <= 0 || height <= 0)
                return false;

            var stride = width * 4;
            var bytes = new byte[stride * height];
            source.CopyPixels(bytes, stride, 0);

            _pxWidth = width;
            _pxHeight = height;
            _pixels = new int[width * height];
            Buffer.BlockCopy(bytes, 0, _pixels, 0, bytes.Length);

            _pixelBitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
            _pixelBitmap.WritePixels(new Int32Rect(0, 0, width, height), _pixels, stride, 0);

            // 贴图和 OCR、马赛克、合成输出都跟着改成这张可写位图，擦过的结果才能一直留着
            _source = _pixelBitmap;
            if (PinImage != null)
                PinImage.Source = _pixelBitmap;

            Log.Write("bgerase: editable " + width + "x" + height);
            return true;
        }

        // ---- 笔画 ----

        private void BeginEraseStroke(Point px)
        {
            if (!EnsureEditablePixels())
                return;

            _erasingStroke = true;
            _eraseLast = px;
            _strokeOp = new EraseOp();
            StampSegment(px, px, EraseRadius);
            Log.Write("bgerase begin at " + (int)px.X + "," + (int)px.Y + " size=" + _eraseSize);
        }

        private void ContinueEraseStroke(Point px)
        {
            if (!_erasingStroke)
                return;

            StampSegment(_eraseLast, px, EraseRadius);
            _eraseLast = px;
        }

        private void EndEraseStroke()
        {
            if (!_erasingStroke)
                return;

            _erasingStroke = false;
            if (_strokeOp != null && _strokeOp.Index.Count > 0)
            {
                _eraseOps.Add(_strokeOp);
                _ops.Add(new AnnoOp { Erase = _strokeOp });
                _hasOpaquePixel = ScanHasOpaque();
                Log.Write("bgerase end: pixels=" + _strokeOp.Index.Count + " opaqueLeft=" + _hasOpaquePixel);
            }

            _strokeOp = null;
        }

        /// <summary>沿一段线把像素 alpha 打到 0（边缘 1px 过渡，异形边缘不至于锯齿得难看）。</summary>
        private void StampSegment(Point a, Point b, double radius)
        {
            if (_pixels == null)
                return;

            var pad = radius + 1.5;
            var x0 = (int)Math.Floor(Math.Min(a.X, b.X) - pad);
            var x1 = (int)Math.Ceiling(Math.Max(a.X, b.X) + pad);
            var y0 = (int)Math.Floor(Math.Min(a.Y, b.Y) - pad);
            var y1 = (int)Math.Ceiling(Math.Max(a.Y, b.Y) + pad);

            x0 = Math.Max(0, x0);
            y0 = Math.Max(0, y0);
            x1 = Math.Min(_pxWidth, x1);
            y1 = Math.Min(_pxHeight, y1);
            if (x1 <= x0 || y1 <= y0)
                return;

            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            var length2 = dx * dx + dy * dy;

            var inner = Math.Max(0.0, radius - 1.0);
            var feather = Math.Max(0.35, radius - inner);

            var rect = new Int32Rect(x0, y0, x1 - x0, y1 - y0);

            for (var y = y0; y < y1; y++)
            {
                var row = y * _pxWidth;
                var py = y + 0.5;
                for (var x = x0; x < x1; x++)
                {
                    var idx = row + x;
                    var color = _pixels[idx];
                    var alpha = (color >> 24) & 0xFF;
                    if (alpha == 0)
                        continue;

                    var px = x + 0.5;
                    double t = 0;
                    if (length2 > 0.0001)
                        t = ((px - a.X) * dx + (py - a.Y) * dy) / length2;
                    t = t < 0 ? 0 : (t > 1 ? 1 : t);

                    var cx = a.X + dx * t;
                    var cy = a.Y + dy * t;
                    var dist = Math.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy));
                    if (dist > radius)
                        continue;

                    var keep = dist <= inner ? 0.0 : (radius - dist) / feather;
                    var newAlpha = (int)Math.Round(alpha * Math.Clamp(keep, 0, 1));
                    if (newAlpha >= alpha)
                        continue;

                    if (_strokeOp != null && _strokeOp.Index.Count < 6000000)
                    {
                        _strokeOp.Index.Add(idx);
                        _strokeOp.Old.Add(color);
                    }

                    _pixels[idx] = (newAlpha << 24) | (color & 0x00FFFFFF);
                }
            }

            FlushRect(rect);
            if (_strokeOp != null)
                _strokeOp.Note(rect);
        }

        /// <summary>把像素数组里的一块刷到可写位图上（只刷改动的那块，拖动时也跟得上）。</summary>
        private void FlushRect(Int32Rect rect)
        {
            if (_pixelBitmap == null || rect.Width <= 0 || rect.Height <= 0)
                return;

            var buffer = new int[rect.Width * rect.Height];
            for (var y = 0; y < rect.Height; y++)
                Array.Copy(_pixels, (rect.Y + y) * _pxWidth + rect.X, buffer, y * rect.Width, rect.Width);

            _pixelBitmap.WritePixels(rect, buffer, rect.Width * 4, 0);
        }

        private bool ScanHasOpaque()
        {
            if (_pixels == null)
                return true;

            for (var i = 0; i < _pixels.Length; i++)
            {
                if ((_pixels[i] >> 24) != 0)
                    return true;
            }

            return false;
        }

        /// <summary>撤销一次背景擦：把那一笔画改过的像素按逆序写回原值。</summary>
        private void UndoErase(EraseOp op)
        {
            if (op == null || _pixels == null)
                return;

            for (var i = op.Index.Count - 1; i >= 0; i--)
                _pixels[op.Index[i]] = op.Old[i];

            if (op.HasRect)
                FlushRect(op.Rect);

            _hasOpaquePixel = ScanHasOpaque();
            AnnoImage?.Refresh();
            Log.Write("bgerase undo: pixels=" + op.Index.Count);
        }

        // ---- 笔头光圈 ----

        /// <summary>原图像素 → 元素 DIP（笔画光圈、滚轮位置换算用）。</summary>
        private Point ToDip(Point px) => new Point(px.X / Math.Max(0.0001, PxPerDip), px.Y / Math.Max(0.0001, PxPerDip));

        /// <summary>笔头跟着鼠标画一个圈，看得出这一下擦多大一块。</summary>
        private void UpdateEraseRing(Point dipPoint, bool visible)
        {
            if (EraseRing == null)
                return;

            if (!visible || !_annoMode || _annoTool != AnnoTool.BgErase)
            {
                HideEraseRing();
                return;
            }

            var radiusDip = EraseRadius / Math.Max(0.0001, PxPerDip);
            EraseRing.Width = radiusDip * 2;
            EraseRing.Height = radiusDip * 2;
            System.Windows.Controls.Canvas.SetLeft(EraseRing, dipPoint.X - radiusDip);
            System.Windows.Controls.Canvas.SetTop(EraseRing, dipPoint.Y - radiusDip);
            EraseRing.Visibility = Visibility.Visible;

            if (EraseRingInner != null)
            {
                var innerRadius = Math.Max(1.5, radiusDip - 1);
                EraseRingInner.Width = innerRadius * 2;
                EraseRingInner.Height = innerRadius * 2;
                System.Windows.Controls.Canvas.SetLeft(EraseRingInner, dipPoint.X - innerRadius);
                System.Windows.Controls.Canvas.SetTop(EraseRingInner, dipPoint.Y - innerRadius);
                EraseRingInner.Visibility = Visibility.Visible;
            }
        }

        private void HideEraseRing()
        {
            if (EraseRing != null)
                EraseRing.Visibility = Visibility.Collapsed;
            if (EraseRingInner != null)
                EraseRingInner.Visibility = Visibility.Collapsed;
        }

        // ---- 自动化验证用 ----

        /// <summary>测试钩子：切到某个工具（截图核对工具条选中态用）。</summary>
        internal void SelectToolForTest(AnnoTool tool)
        {
            EnterAnnoMode();
            _annoTool = tool;
            RefreshToolSelection();
            RefreshSizeLabel();
        }

        /// <summary>测试钩子：擦一个小洞、复制到剪贴板，再读回来看 PNG（保透明）那一路在不在。</summary>
        internal void RunCopyTest()
        {
            SelectToolForTest(AnnoTool.BgErase);
            EnsureEditablePixels();
            _eraseSize = 60;
            BeginEraseStroke(new Point(_pxWidth / 2.0, _pxHeight / 2.0));
            EndEraseStroke();

            CopyComposite();

            var hasPng = false;
            long pngLength = 0;
            try
            {
                hasPng = System.Windows.Clipboard.ContainsData("PNG");
                if (hasPng)
                {
                    var data = System.Windows.Clipboard.GetData("PNG");
                    if (data is System.IO.MemoryStream ms)
                        pngLength = ms.Length;
                }
            }
            catch (Exception ex)
            {
                Log.Write("copytest read failed: " + ex.Message);
            }

            var hasBitmap = false;
            try
            {
                hasBitmap = System.Windows.Clipboard.ContainsImage();
            }
            catch
            {
            }

            Log.Write("copytest: pngFormat=" + hasPng + " pngBytes=" + pngLength + " dib=" + hasBitmap
                      + " eraseOps=" + _eraseOps.Count);
        }

        /// <summary>
        /// 测试钩子：进批注态、用背景擦沿给定折线擦一遍、把合成结果存成 PNG，
        /// 再撤销一次并存第二张，方便核对「擦成透明」和「撤销能还原」。
        /// </summary>
        internal void RunBgEraseTest(string outPathA, string outPathB, Point[] path, double size)
        {
            EnterAnnoMode();
            _annoTool = AnnoTool.BgErase;
            RefreshToolSelection();
            _eraseSize = size;

            BeginEraseStroke(path[0]);
            for (var i = 1; i < path.Length; i++)
                ContinueEraseStroke(path[i]);
            EndEraseStroke();

            var withErase = RenderComposite();
            ScreenCapture.SavePng(withErase, outPathA);

            UndoAnno();
            var undone = RenderComposite();
            ScreenCapture.SavePng(undone, outPathB);

            var transparent = 0;
            var probe = ScreenCapture.Normalize(withErase);
            var stride = probe.PixelWidth * 4;
            var bytes = new byte[stride * probe.PixelHeight];
            probe.CopyPixels(bytes, stride, 0);
            for (var i = 3; i < bytes.Length; i += 4)
            {
                if (bytes[i] == 0)
                    transparent++;
            }

            var transparentAfterUndo = 0;
            var probe2 = ScreenCapture.Normalize(undone);
            var bytes2 = new byte[stride * probe2.PixelHeight];
            probe2.CopyPixels(bytes2, stride, 0);
            for (var i = 3; i < bytes2.Length; i += 4)
            {
                if (bytes2[i] == 0)
                    transparentAfterUndo++;
            }

            Log.Write("bgtest: " + probe.PixelWidth + "x" + probe.PixelHeight
                      + " transparentPx=" + transparent
                      + " afterUndo=" + transparentAfterUndo
                      + " eraseOps=" + _eraseOps.Count
                      + " out=" + outPathA);
        }


        // ---- 透明处点击穿透 ----

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            try
            {
                var source = PresentationSource.FromVisual(this) as System.Windows.Interop.HwndSource;
                source?.AddHook(WndProcHook);
            }
            catch
            {
            }
        }

        private IntPtr WndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != WM_NCHITTEST)
                return IntPtr.Zero;

            // 批注/识图态整张图都要能点（不然擦出来的洞里点不到工具条）
            if (_annoMode || _textMode)
                return IntPtr.Zero;

            PrepareHitTest();
            if (_pixels == null || !_hasOpaquePixel)
                return IntPtr.Zero;

            var screenX = (short)(lParam.ToInt64() & 0xFFFF);
            var screenY = (short)((lParam.ToInt64() >> 16) & 0xFFFF);

            if (!Native.GetWindowRect(hwnd, out var rect))
                return IntPtr.Zero;

            var localX = (screenX - rect.Left) / Math.Max(0.05, _zoom);
            var localY = (screenY - rect.Top) / Math.Max(0.05, _zoom);

            var px = (int)Math.Floor(localX);
            var py = (int)Math.Floor(localY);
            if (px < 0 || py < 0 || px >= _pxWidth || py >= _pxHeight)
                return IntPtr.Zero;   // 工具条那一行、或边界外：正常处理

            var alpha = (_pixels[py * _pxWidth + px] >> 24) & 0xFF;
            if (alpha >= HitAlphaThreshold)
                return IntPtr.Zero;

            handled = true;
            return new IntPtr(HTTRANSPARENT);
        }

        private int _alphaProbe = -1;   // -1 没扫过；0 整张不透明；1 有透明像素（可能是透明 PNG，也可能擦过）

        /// <summary>
        /// 先看这张贴图到底有没有透明像素：截图那种全不透明的别再白拷一份像素。
        /// 有透明像素时才建可写位图，命中测试才知道哪块该"点得穿"。
        /// </summary>
        private void PrepareHitTest()
        {
            if (_pixels != null)
                return;

            if (_alphaProbe < 0)
            {
                _alphaProbe = 0;
                var hasOpaque = false;
                try
                {
                    var source = ScreenCapture.Normalize(_source);
                    var stride = source.PixelWidth * 4;
                    var bytes = new byte[stride * source.PixelHeight];
                    source.CopyPixels(bytes, stride, 0);

                    for (var i = 3; i < bytes.Length; i += 4)
                    {
                        var a = bytes[i];
                        if (a != 255)
                            _alphaProbe = 1;
                        if (a != 0)
                            hasOpaque = true;

                        if (_alphaProbe == 1 && hasOpaque)
                            break;
                    }

                    if (_alphaProbe == 1)
                        _hasOpaquePixel = hasOpaque || ScanHasOpaque(source);
                }
                catch
                {
                    _alphaProbe = 0;
                }
            }

            if (_alphaProbe == 1)
                EnsureEditablePixels();
        }

        private static bool ScanHasOpaque(BitmapSource source)
        {
            try
            {
                var stride = source.PixelWidth * 4;
                var bytes = new byte[stride * source.PixelHeight];
                source.CopyPixels(bytes, stride, 0);
                for (var i = 3; i < bytes.Length; i += 4)
                {
                    if (bytes[i] != 0)
                        return true;
                }
            }
            catch
            {
            }

            return false;
        }
    }
}
