using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Point = System.Windows.Point;

namespace PinOCR
{
    /// <summary>
    /// 滚动截图：在指定区域外面套一圈“框”，框本身对鼠标完全透明（WS_EX_TRANSPARENT），
    /// 所以滚轮事件直接落到下面的应用里，由应用自己滚动；这里定时抓区域内的画面，
    /// 比对相邻两帧画面向上滑动了多少像素，只把新露出来的那几行拼到右侧预览里，越滚越长。
    /// 参考钉钉/微信的滚动截图：框内滚动 → 右侧预览变长 → 确认 / 保存 / 取消。
    /// </summary>
    internal sealed class ScrollCapture
    {
        private readonly Rectangle _region;
        private readonly double _scale;
        private readonly ScrollFrameWindow _frame;
        private readonly ScrollPreviewWindow _preview;
        private readonly DispatcherTimer _poll;

        private readonly List<BitmapSource> _segments = new List<BitmapSource>();
        private byte[] _prev;
        private int _prevStride;
        private int _prevWidth;
        private int _prevHeight;
        private int _totalHeight;
        private int _idleTicks;
        private int _missTicks;
        private bool _closed;

        private const int MaxTotalHeight = 20000;
        private const int PollMs = 250;
        private const int MaxShiftPixels = 512;      // 单次能识别的最大滚动距离
        private const double MatchTolerance = 9.0;   // 平均通道差，超过就当没对上

        internal static ScrollCapture Start(Rectangle physicalRegion)
        {
            var capture = new ScrollCapture(physicalRegion);
            capture.Begin();
            return capture;
        }

        private ScrollCapture(Rectangle region)
        {
            _region = new Rectangle(region.Left, region.Top, Math.Max(40, region.Width), Math.Max(40, region.Height));
            _scale = Native.GetScaleForPoint(_region.Left + 1, _region.Top + 1);
            _frame = new ScrollFrameWindow(_region, _scale, this);
            _preview = new ScrollPreviewWindow(this, _region, _scale);
            _poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(PollMs) };
            _poll.Tick += (s, e) => Poll();
        }

        private void Begin()
        {
            _frame.Show();
            _frame.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
            Native.MakeClickThrough(new WindowInteropHelper(_frame).Handle);

            _preview.Show();

            // 底图先抓一张，用户不滚动时也有内容可预览
            var first = Capture();
            if (first != null)
                AddSegment(first);

            _preview.UpdateStatus();
            _poll.Start();
            Log.Write("scroll begin: " + _region + " scale=" + _scale
                + " frame=" + _frame.Left.ToString("F1") + "," + _frame.Top.ToString("F1")
                + " " + _frame.Width.ToString("F1") + "x" + _frame.Height.ToString("F1")
                + " preview=" + _preview.Left.ToString("F1") + "," + _preview.Top.ToString("F1"));
        }

        private BitmapSource Capture()
        {
            try
            {
                var image = ScreenCapture.Capture(_region);
                return ScreenCapture.Normalize(image);
            }
            catch (Exception ex)
            {
                Log.Write("scroll capture failed: " + ex.Message);
                return null;
            }
        }

        private void Poll()
        {
            if (_closed)
                return;

            var frame = Capture();
            if (frame == null)
                return;

            int stride;
            var bytes = ToBytes(frame, out stride);
            var width = frame.PixelWidth;
            var height = frame.PixelHeight;

            if (_prev == null || _prevStride != stride || _prevWidth != width || _prevHeight != height)
            {
                Remember(bytes, stride, width, height);
                return;
            }

            if (SameBytes(_prev, bytes))
            {
                _idleTicks++;
                if (_idleTicks == 8 && _segments.Count <= 1)
                    _preview.SetHint("没检测到滚动。把鼠标放到框里，用滚轮往下滚就行。");
                return;
            }

            _idleTicks = 0;

            // 相邻两帧比对：画面向上滑了多少像素 = 这一帧新露出来的行数
            double score;
            var shift = FindShift(bytes, stride, width, height, out score);
            if (shift <= 0)
            {
                if (_missTicks++ < 5)
                    Log.Write("scroll miss: shift=" + shift + " score=" + score.ToString("F1"));
                Remember(bytes, stride, width, height);
                return;
            }

            _missTicks = 0;

            if (_totalHeight + shift > MaxTotalHeight)
            {
                _preview.SetHint("已经拼得很长了（" + _totalHeight + " px），建议先确认或保存。");
                Remember(bytes, stride, width, height);
                return;
            }

            var segment = new CroppedBitmap(frame, new Int32Rect(0, height - shift, width, shift));
            segment.Freeze();
            AddSegment(segment);
            Remember(bytes, stride, width, height);
            Log.Write("scroll append: shift=" + shift + " score=" + score.ToString("F1") + " total=" + _totalHeight);
        }

        private void Remember(byte[] bytes, int stride, int width, int height)
        {
            _prev = bytes;
            _prevStride = stride;
            _prevWidth = width;
            _prevHeight = height;
        }

        private void AddSegment(BitmapSource segment)
        {
            _segments.Add(segment);
            _totalHeight += segment.PixelHeight;

            _preview.AddSegment(segment);
            _preview.UpdateStatus();
        }

        /// <summary>
        /// 在新帧里找出“旧画面整体上移了多少像素”。找到返回位移（>0），找不到返回 -1。
        /// 用抽行抽列的逐像素差打分：真正对齐时差接近 0，错位一格就会明显变大，
        /// 所以即使文字行行长得一样也不会误配。
        /// </summary>
        private int FindShift(byte[] current, int stride, int width, int height, out double bestScore)
        {
            bestScore = 999;
            var maxShift = Math.Min(MaxShiftPixels, height - 40);
            if (maxShift < 6)
                return -1;

            var best = -1;
            for (var shift = 6; shift <= maxShift; shift++)
            {
                var rows = height - shift;             // 两帧重叠的行数
                long diff = 0;
                long count = 0;

                for (var r = 0; r < rows; r += 5)
                {
                    var aOff = (r + shift) * stride;   // 新帧
                    var bOff = r * stride;             // 旧帧
                    for (var x = 0; x < stride; x += 16)
                    {
                        diff += Math.Abs(current[aOff + x] - _prev[bOff + x]);
                        diff += Math.Abs(current[aOff + x + 1] - _prev[bOff + x + 1]);
                        diff += Math.Abs(current[aOff + x + 2] - _prev[bOff + x + 2]);
                        count += 3;
                    }
                }

                if (count == 0)
                    continue;

                var score = (double)diff / count;
                if (score < bestScore - 0.001)
                {
                    bestScore = score;
                    best = shift;
                }
                else if (score < bestScore + 0.001 && shift > best)
                {
                    // 分数一样时取更大的位移（多拼一点，少留重复）
                    best = shift;
                }
            }

            if (bestScore > MatchTolerance)
            {
                bestScore = bestScore;
                return -1;
            }

            return best;
        }

        private static byte[] ToBytes(BitmapSource source, out int stride)
        {
            var normalized = ScreenCapture.Normalize(source);
            stride = normalized.PixelWidth * 4;
            var bytes = new byte[stride * normalized.PixelHeight];
            normalized.CopyPixels(bytes, stride, 0);
            return bytes;
        }

        private static bool SameBytes(byte[] a, byte[] b)
        {
            if (a.Length != b.Length)
                return false;

            for (var i = 0; i < a.Length; i += 256)
            {
                if (a[i] != b[i])
                    return false;
            }

            return true;
        }

        // ---- 对外动作 ----

        internal int TotalHeight => _totalHeight;

        internal int Width => _region.Width;

        internal int SegmentCount => _segments.Count;

        internal string Describe()
            => _segments.Count <= 1
                ? "还没开始滚动 · 区域 " + _region.Width + "×" + _region.Height
                : "已拼接 " + _segments.Count + " 段 · 总高 " + _totalHeight + " px";

        internal BitmapSource Compose()
        {
            if (_segments.Count == 0)
                return null;

            var width = _segments[0].PixelWidth;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                double y = 0;
                foreach (var segment in _segments)
                {
                    dc.DrawImage(segment, new Rect(0, y, segment.PixelWidth, segment.PixelHeight));
                    y += segment.PixelHeight;
                }
            }

            var bitmap = new RenderTargetBitmap(width, Math.Max(1, _totalHeight), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }

        internal void Confirm()
        {
            var image = Compose();
            Close();

            if (image == null)
                return;

            var pinned = new PinnedWindow(image, _region.Left, _region.Top);
            pinned.Show();
            Tips.Show("滚动截图已贴到屏幕上\n双击 / Esc 可关闭这张贴图", _region.Left, _region.Top);
        }

        internal void SaveTo(string path)
        {
            var image = Compose();
            if (image == null)
            {
                Toast.Show("还没有可保存的内容，先在框里滚动一下");
                return;
            }

            try
            {
                ScreenCapture.SavePng(image, path);
                Toast.Show("已保存：" + path);
                Close();
            }
            catch (Exception ex)
            {
                Toast.Show("保存失败：" + ex.Message);
            }
        }

        internal void Close()
        {
            if (_closed)
                return;

            _closed = true;
            _poll.Stop();
            _segments.Clear();
            _preview.Close();
            _frame.Close();
        }
    }
}
