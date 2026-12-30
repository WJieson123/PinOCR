using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Point = System.Windows.Point;

namespace PinOCR
{
    /// <summary>
    /// 贴在屏幕上的图片窗口：无边框、置顶、可拖动、滚轮缩放，鼠标停上去右键出菜单（含文字识别）。
    /// 识别结果**不再另开窗口**，而是直接盖在这张贴图的对应位置上，可就地按字选择复制（单击单字、拖动连续选、可跨行）。
    /// </summary>
    public partial class PinnedWindow : Window
    {
        private static readonly Brush BandIdle = new SolidColorBrush(Color.FromArgb(0x18, 0x3B, 0x9E, 0xFF));
        private static readonly Brush BandIdleEdge = new SolidColorBrush(Color.FromArgb(0x3A, 0x3B, 0x9E, 0xFF));
        private static readonly Brush BandPick = new SolidColorBrush(Color.FromArgb(0x5E, 0x3B, 0x9E, 0xFF));
        private static readonly Brush BandPickEdge = new SolidColorBrush(Color.FromRgb(0x3B, 0x9E, 0xFF));

        private BitmapSource _source;    // 第一次「背景擦」后会换成可写位图（擦出的透明要能一直留着）
        private double _zoom;
        private double _physLeft;
        private double _physTop;
        private bool _busy;

        // 右键菜单是在图片上的哪一点弹出来的：自动点击截图把这个点当点击点


        // 文字识别（原位）状态
        private List<OcrLineBox> _ocrLines;
        private readonly List<Border> _bands = new List<Border>();
        private readonly List<Rect> _bandRects = new List<Rect>();
        private readonly List<Border> _charHighlights = new List<Border>();
        private System.Windows.Media.Animation.DoubleAnimation _textHintFade;
        private EventHandler _textHintFadeDone;
        private bool _textMode;
        private bool _drag;
        private OcrTextSelect.Hit _anchor;
        private OcrTextSelect.Hit _caret;

        public PinnedWindow(BitmapSource source, double physLeft, double physTop, double zoom = 1.0, bool pending = false)
        {
            InitializeComponent();

            _source = ScreenCapture.Normalize(source);
            _zoom = zoom;
            _physLeft = physLeft;
            _physTop = physTop;

            PinImage.Source = _source;

            // 待确认贴图：虚线框 + 图片外面的确认条（滚轮调透明度、中键落定）
            if (pending)
            {
                EnterPending();

                // 第一次 Show 之前就把 DIP 尺寸算对（图片 + 确认条那一行）。
                // 等窗口出来再改高度的话，分层窗口只重画脏区，旧的确认条像素会残留在图片上。
                var scale = Native.GetScaleForPoint(_physLeft + 1, _physTop + 1);
                if (scale <= 0)
                    scale = 1.0;

                var dipWidth = Math.Max(1.0, _source.PixelWidth * _zoom) / scale;
                var dipHeight = Math.Max(1.0, _source.PixelHeight * _zoom) / scale;

                Width = dipWidth;
                Height = dipHeight + MeasurePendingHeight(dipWidth);
            }

            Loaded += OnLoaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            ApplyLayout();

            // 待确认态有虚线框和确认条，够醒目了，不再叠一次高亮闪烁；落定时才闪
            if (!_pending)
                PlayPinFlash();
        }

        /// <summary>贴上来先亮一圈蓝边（2px），停 1 秒后淡出，之后不再出现。</summary>
        private void PlayPinFlash()
        {
            if (FlashBorder == null)
                return;

            FlashBorder.Visibility = Visibility.Visible;
            FlashBorder.Opacity = 1;

            // 用 DispatcherTimer 计时而不是动画的 BeginTime：远程桌面/无渲染时动画时钟可能不走，
            // 那样边框会一直亮着。计时器一定会到点，淡出只是“好看一点”，失败就直接隐藏。
            var hold = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000) };
            hold.Tick += (s, e) =>
            {
                hold.Stop();
                FadeOutPinFlash();
            };
            hold.Start();
        }

        private void FadeOutPinFlash()
        {
            var fade = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(400))
            {
                EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }
            };

            fade.Completed += (s, e) => HidePinFlash();
            FlashBorder.BeginAnimation(OpacityProperty, fade);

            // 兜底：动画没跑起来也要收掉高亮，绝不留下一条常亮的框
            var guard = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            guard.Tick += (s, e) =>
            {
                guard.Stop();
                HidePinFlash();
            };
            guard.Start();
        }

        private void HidePinFlash()
        {
            if (FlashBorder == null)
                return;

            FlashBorder.BeginAnimation(OpacityProperty, null);
            FlashBorder.Opacity = 0;
            FlashBorder.Visibility = Visibility.Collapsed;
        }

        /// <summary>按当前缩放比摆好窗口：DIP 尺寸给 WPF，物理像素尺寸/位置交给 SetWindowPos，避免高分屏下错位。</summary>
        private void ApplyLayout()
        {
            var scale = Native.GetScaleForPoint(_physLeft + 1, _physTop + 1);
            if (scale <= 0)
                scale = 1.0;

            var pixelWidth = Math.Max(1.0, _source.PixelWidth * _zoom);
            var pixelHeight = Math.Max(1.0, _source.PixelHeight * _zoom);

            var imageDipWidth = pixelWidth / scale;
            var imageDipHeight = pixelHeight / scale;

            // 批注工具条 / 待确认的确认条都在图片外面：窗口为它们加高，图片区域尺寸保持不变
            var toolbarHeight = _annoMode ? MeasureToolbarHeight(imageDipWidth) : 0;
            var pendingHeight = OpacityMode ? MeasurePendingHeight(imageDipWidth) : 0;
            var extraDipHeight = toolbarHeight + pendingHeight;

            Width = imageDipWidth;
            Height = imageDipHeight + extraDipHeight;

            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero)
                return;

            var physicalHeight = (int)Math.Max(1, Math.Round(pixelHeight + extraDipHeight * scale));

            Native.SetWindowPos(hwnd, IntPtr.Zero,
                (int)Math.Round(_physLeft), (int)Math.Round(_physTop),
                (int)Math.Max(1, Math.Round(pixelWidth)), physicalHeight,
                Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);

            if (_textMode)
                RebuildTextBands();

            if (_annoMode)
                FitToolbarWidth();
        }

        /// <summary>工具条折行后的真实高度（DIP），用于给窗口留出下方空间。</summary>
        private double MeasureToolbarHeight(double availableWidth)
        {
            if (AnnoToolbar == null || AnnoToolbarPanel == null)
                return 0;

            var width = Math.Max(120, availableWidth - 8);
            AnnoToolbarPanel.Width = width;
            AnnoToolbar.Measure(new Size(width + 8, double.PositiveInfinity));
            var height = AnnoToolbar.DesiredSize.Height;

            return height > 0 ? height : 34;
        }


        private void SyncPhysicalFromWindow()
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero)
                return;

            if (Native.GetWindowRect(hwnd, out var rect))
            {
                _physLeft = rect.Left;
                _physTop = rect.Top;
            }
        }

        private void SetZoom(double zoom)
        {
            _zoom = Math.Clamp(zoom, 0.1, 8.0);
            SyncPhysicalFromWindow();
            ApplyLayout();
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);

            // 待确认 / 调整中：滚轮只调这张图的不透明度（图片外面有读数），缩放等落定后再用
            if (OpacityMode)
            {
                AdjustOpacity(e.Delta > 0 ? 1 : -1);
                e.Handled = true;
                return;
            }

            // 批注态：滚轮只作用于"当前真正在编辑/刚画的那一笔"，空白处滚动不做任何响应；
            // 放大缩小仍用 Ctrl+滚轮。
            if (_annoMode && (Keyboard.Modifiers & ModifierKeys.Control) == 0)
            {
                TryAdjustAnnoByWheel(e.Delta > 0 ? 1 : -1, ToPixels(e.GetPosition(AnnoLayer)));
                e.Handled = true;
                return;
            }

            SetZoom(e.Delta > 0 ? _zoom * 1.1 : _zoom / 1.1);
            e.Handled = true;
        }

        private DateTime _lastDownUtc = DateTime.MinValue;
        private Point _lastDownPoint;

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            base.OnMouseDown(e);

            // 待确认：按一下鼠标中键就算落定（贴到屏幕 + 复制到剪贴板）；调整中：中键 = 完成。
            // 只认落在这张图/确认条上的中键，鼠标在别处按中键不受影响。
            if (OpacityMode && e.ChangedButton == MouseButton.Middle)
            {
                e.Handled = true;
                AcceptOpacity();
            }
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);

            if (_textMode || _annoMode)
                return;

            var pos = e.GetPosition(this);
            var now = DateTime.UtcNow;
            var isDouble = e.ClickCount >= 2 ||
                           ((now - _lastDownUtc).TotalMilliseconds <= 420 &&
                            Math.Abs(pos.X - _lastDownPoint.X) <= 8 &&
                            Math.Abs(pos.Y - _lastDownPoint.Y) <= 8);

            _lastDownUtc = now;
            _lastDownPoint = pos;

            // 双击贴图 = 关掉这张贴图（单击仍是按住拖动）
            if (isDouble)
            {
                e.Handled = true;
                Close();
                return;
            }

            if (e.ClickCount == 1)
            {
                try
                {
                    DragMove();
                }
                catch (InvalidOperationException)
                {
                }

                SyncPhysicalFromWindow();
            }
        }

        protected override void OnMouseEnter(MouseEventArgs e)
        {
            base.OnMouseEnter(e);
            if (!_textMode && !_annoMode)
                HoverBorder.Opacity = 1;
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            HoverBorder.Opacity = 0;
        }

        /// <summary>识别/批注模式下右键 = 退出该模式；普通模式交回给右键菜单。</summary>
        protected override void OnPreviewMouseRightButtonUp(MouseButtonEventArgs e)
        {
            // 待确认态：右键只出透明度百分比 + 确认/取消，不弹识别批注那套
            if (_pending)
            {
                ShowPendingMenu();
                e.Handled = true;
                return;
            }

            // 调整透明度时：右键 = 收工（和批注/识字态右键退出的习惯一致）
            if (_adjusting)
            {
                ExitAdjust();
                e.Handled = true;
                return;
            }

            if (_textMode)
            {
                ExitTextMode();
                e.Handled = true;
                return;
            }

            if (_annoMode)
            {
                if (!CancelAnnoText())
                    ExitAnnoMode();

                e.Handled = true;
                return;
            }

            base.OnPreviewMouseRightButtonUp(e);
        }


        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);

            if (e.Key == Key.Escape)
            {
                if (CancelAnnoText())
                {
                    e.Handled = true;
                    return;
                }

                if (_annoMode)
                    ExitAnnoMode();
                else if (_textMode)
                    ExitTextMode();
                else if (_adjusting)
                    ExitAdjust();
                else
                    Close();

                e.Handled = true;
                return;
            }

            if (_annoMode)
            {
                if (e.Key == Key.Z && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
                {
                    UndoAnno();
                    e.Handled = true;
                    return;
                }

                if (TrySelectToolByNumber(e.Key))
                {
                    e.Handled = true;
                    return;
                }

                return;
            }

            if (!_textMode)
                return;

            if (e.Key == Key.A && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                SelectAllLines();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.C && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                if (OcrTextSelect.HasSelection(_anchor, _caret))
                    CopyPickedLines();
                else
                    CopyAllLines();
                e.Handled = true;
            }
        }

        // ---- 文字识别（在原贴图位置上） ----

        private void OcrWinItem_Click(object sender, RoutedEventArgs e) => StartOcr("windows");

        private void OcrPaddleItem_Click(object sender, RoutedEventArgs e) => StartOcr("paddle");

        private async void StartOcr(string engine)
        {
            if (_busy)
                return;

            if (_textMode)
            {
                ExitTextMode();
                return;
            }

            if (_annoMode)
                ExitAnnoMode();

            _busy = true;
            var previousCursor = Cursor;
            Cursor = Cursors.Wait;
            Log.Write("ocr click: start source=" + _source.PixelWidth + "x" + _source.PixelHeight + " engine=" + engine);

            try
            {
                var outcome = await OcrService.RecognizeAsync(_source, engine);
                Log.Write("ocr click: done failure='" + outcome.Failure + "' lines=" + outcome.LineCount +
                          " ms=" + outcome.ElapsedMs);

                if (outcome.PaddleMissingPlugin)
                {
                    var dlg = new PaddleMissingWindow(() => OpenSettings?.Invoke()) { Owner = this };
                    dlg.ShowDialog();
                }

                if (!string.IsNullOrEmpty(outcome.Failure))
                {
                    Toast.Show("识别失败：" + outcome.Failure, _physLeft, _physTop);
                    return;
                }

                if (outcome.Lines == null || outcome.Lines.Count == 0 || string.IsNullOrWhiteSpace(outcome.Text))
                {
                    Toast.Show("没识别到文字。图片可能只有图形，或文字太小、太模糊。", _physLeft, _physTop);
                    return;
                }

                EnterTextMode(outcome);
            }
            catch (Exception ex)
            {
                Toast.Show("识别出错：" + ex.Message, _physLeft, _physTop);
            }
            finally
            {
                Cursor = previousCursor;
                _busy = false;
            }
        }

        private void EnterTextMode(OcrOutcome outcome)
        {
            _ocrLines = outcome.Lines;
            ClearSelection();

            _textMode = true;
            TextLayer.Visibility = Visibility.Visible;
            HoverBorder.Opacity = 0;
            Cursor = Cursors.Cross;

            RebuildTextBands();

            ShowTextHint("识别 " + outcome.LineCount + " 行（" + outcome.ElapsedMs + " ms）· 单击选一个字，拖动连续选字、可跨行 · Ctrl+A 全选 · Esc/右键 退出");

            try
            {
                Activate();
                Focus();
            }
            catch
            {
            }

            Log.Write("text mode on: lines=" + _ocrLines.Count);
        }

        private void ExitTextMode()
        {
            _textMode = false;
            _drag = false;
            ClearSelection();

            TextLayer.Visibility = Visibility.Collapsed;
            TextLayer.Children.Clear();
            _bands.Clear();
            _bandRects.Clear();
            _charHighlights.Clear();
            TextHint.Visibility = Visibility.Collapsed;
            Cursor = Cursors.Arrow;

            _ocrLines = null;
            Log.Write("text mode off");
        }

        /// <summary>把每行的原图坐标换算成当前窗口内的 DIP 坐标，重建定位框。</summary>
        private void RebuildTextBands()
        {
            if (TextLayer == null || _ocrLines == null)
                return;

            TextLayer.Children.Clear();
            _bands.Clear();
            _bandRects.Clear();
            _charHighlights.Clear();

            var dipWidth = ImageHost.ActualWidth > 1 ? ImageHost.ActualWidth : Width;
            var dipHeight = ImageHost.ActualHeight > 1 ? ImageHost.ActualHeight : Height;

            var scaleX = dipWidth / Math.Max(1.0, _source.PixelWidth);
            var scaleY = dipHeight / Math.Max(1.0, _source.PixelHeight);

            for (var i = 0; i < _ocrLines.Count; i++)
            {
                var line = _ocrLines[i];

                var band = new Border
                {
                    Background = BandIdle,
                    BorderBrush = BandIdleEdge,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(2),
                    IsHitTestVisible = false,
                    ToolTip = line.Text
                };

                var left = Math.Max(0, line.X * scaleX - 1);
                var top = Math.Max(0, line.Y * scaleY - 1);
                band.Width = Math.Max(3, line.W * scaleX + 2);
                band.Height = Math.Max(5, line.H * scaleY + 2);
                Canvas.SetLeft(band, left);
                Canvas.SetTop(band, top);

                TextLayer.Children.Add(band);
                _bands.Add(band);
                _bandRects.Add(new Rect(left, top, band.Width, band.Height));
            }

            RefreshSelection();
        }

        private void TextLayer_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!_textMode)
                return;

            e.Handled = true;
            ClearSelection();

            _drag = true;
            var hit = OcrTextSelect.HitTest(_ocrLines, _bandRects, e.GetPosition(TextLayer));
            _anchor = hit;
            _caret = hit;
            if (hit != null)
                RefreshSelection();

            TextLayer.CaptureMouse();
        }

        private void TextLayer_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_textMode || !_drag)
                return;

            var hit = OcrTextSelect.HitTest(_ocrLines, _bandRects, e.GetPosition(TextLayer));
            if (hit == null)
                return;

            _caret = hit;
            RefreshSelection();
        }

        private void TextLayer_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_textMode || !_drag)
                return;

            e.Handled = true;
            _drag = false;
            TextLayer.ReleaseMouseCapture();

            var hit = OcrTextSelect.HitTest(_ocrLines, _bandRects, e.GetPosition(TextLayer));
            if (hit != null)
                _caret = hit;

            if (!OcrTextSelect.HasSelection(_anchor, _caret))
            {
                ShowTextHint("这里没有文字，点到字上再选；拖动可连续选字、跨行选择 · Esc/右键 退出");
                return;
            }

            CopyPickedLines();
        }

        /// <summary>重画选中高亮：行底纹保持淡色，选中的字逐个铺蓝底。</summary>
        private void RefreshSelection()
        {
            foreach (var hl in _charHighlights)
                TextLayer.Children.Remove(hl);
            _charHighlights.Clear();

            for (var i = 0; i < _bands.Count; i++)
            {
                _bands[i].Background = BandIdle;
                _bands[i].BorderBrush = BandIdleEdge;
                _bands[i].BorderThickness = new Thickness(1);
            }

            if (!OcrTextSelect.HasSelection(_anchor, _caret))
                return;

            var start = FlatIndex(_anchor);
            var end = FlatIndex(_caret);
            if (start > end)
                (start, end) = (end, start);

            var flat = 0;
            for (var i = 0; i < _ocrLines.Count; i++)
            {
                var line = _ocrLines[i];
                var n = line.Text?.Length ?? 0;
                if (n <= 0)
                {
                    flat += n;
                    continue;
                }

                var lineStart = flat;
                var lineEnd = flat + n - 1;
                var s = Math.Max(lineStart, start);
                var e = Math.Min(lineEnd, end);
                flat += n;
                if (e < s)
                    continue;

                var band = _bandRects[i];
                var slotW = band.Width / n;
                for (var slot = s - lineStart; slot <= e - lineStart; slot++)
                {
                    var hl = new Border
                    {
                        Background = BandPick,
                        BorderBrush = BandPickEdge,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(2),
                        IsHitTestVisible = false
                    };
                    Canvas.SetLeft(hl, band.X + slot * slotW);
                    Canvas.SetTop(hl, band.Y);
                    hl.Width = slotW;
                    hl.Height = band.Height;
                    TextLayer.Children.Add(hl);
                    _charHighlights.Add(hl);
                }

                _bands[i].BorderBrush = BandPickEdge;
            }
        }

        private int FlatIndex(OcrTextSelect.Hit hit)
        {
            var idx = 0;
            for (var i = 0; i < hit.Line; i++)
                idx += _ocrLines[i].Text?.Length ?? 0;
            return idx + hit.Slot;
        }

        private void ClearSelection()
        {
            _anchor = null;
            _caret = null;
            RefreshSelection();
        }

        private void SelectAllLines()
        {
            if (_ocrLines == null || _ocrLines.Count == 0)
                return;

            var lastLine = _ocrLines.Count - 1;
            var lastSlot = (_ocrLines[lastLine].Text?.Length ?? 1) - 1;
            _anchor = new OcrTextSelect.Hit { Line = 0, Slot = 0 };
            _caret = new OcrTextSelect.Hit { Line = lastLine, Slot = Math.Max(0, lastSlot) };
            RefreshSelection();
            CopyPickedLines();
        }

        private void CopyPickedLines()
        {
            if (_ocrLines == null || !OcrTextSelect.HasSelection(_anchor, _caret))
                return;

            var text = OcrTextSelect.SelectedText(_ocrLines, _anchor, _caret);
            if (string.IsNullOrWhiteSpace(text))
                return;

            var copied = ClipboardHelper.SetText(text);

            ShowTextHint(copied
                ? "已选中 " + text.Length + " 字，已复制到剪贴板 · Ctrl+A 全选 · Esc/右键 退出"
                : "已选中 " + text.Length + " 字，但剪贴板被占用，请再点一次或按 Ctrl+C · Esc/右键 退出");
        }

        /// <summary>没有框选时，Ctrl+C 回退复制识别到的全部文字。</summary>
        private void CopyAllLines()
        {
            if (_ocrLines == null || _ocrLines.Count == 0)
                return;

            var sb = new StringBuilder();
            foreach (var line in _ocrLines)
            {
                if (!string.IsNullOrWhiteSpace(line.Text))
                    sb.AppendLine(line.Text);
            }

            var text = sb.ToString().TrimEnd();
            if (string.IsNullOrWhiteSpace(text))
                return;

            var copied = ClipboardHelper.SetText(text);

            ShowTextHint(copied
                ? "已复制全部 " + text.Length + " 字到剪贴板 · Esc/右键 退出"
                : "剪贴板被占用，请再按一次 Ctrl+C · Esc/右键 退出");
        }

        /// <summary>
        /// 识别态提示条：新手模式关掉就不弹；显示 2 秒后自动淡出，避免压住图片里的文字。
        /// 与批注态的 <c>ShowAnnoHint</c> 共用同一个 TextHint。
        /// </summary>
        private void ShowTextHint(string text)
        {
            if (!Tips.Enabled)
            {
                TextHint.Visibility = Visibility.Collapsed;
                return;
            }

            TextHintText.Text = text;
            TextHint.BeginAnimation(UIElement.OpacityProperty, null);
            TextHint.Opacity = 1;
            TextHint.Visibility = Visibility.Visible;

            // 解绑上一次淡出回调，避免重复弹提示时旧回调提前隐藏新提示。
            if (_textHintFade != null && _textHintFadeDone != null)
                _textHintFade.Completed -= _textHintFadeDone;

            _textHintFade = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(400))
            {
                BeginTime = TimeSpan.FromSeconds(2),
                FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop
            };
            _textHintFadeDone = (s, e) =>
            {
                if (!_textMode)
                    return;
                TextHint.Visibility = Visibility.Collapsed;
                TextHint.Opacity = 1;
            };
            _textHintFade.Completed += _textHintFadeDone;
            TextHint.BeginAnimation(UIElement.OpacityProperty, _textHintFade);
        }

        // ---- 菜单里的其它项 ----

        private static bool TryCopyText(string text) => ClipboardHelper.SetText(text);

        private void CopyImage_Click(object sender, RoutedEventArgs e)
        {
            var image = RenderComposite();
            Toast.Show(ClipboardHelper.SetImage(image)
                    ? (_shapes.Count > 0 ? "带批注的图片已复制到剪贴板" : "图片已复制到剪贴板")
                    : "复制图片失败，剪贴板被其他程序占用",
                _physLeft, _physTop);
        }

        private void SaveAs_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Title = "保存图片",
                Filter = "PNG 图片 (*.png)|*.png|JPEG 图片 (*.jpg)|*.jpg",
                FileName = "贴图_" + DateTime.Now.ToString("yyyyMMdd_HHmmss")
            };

            if (dialog.ShowDialog() != true)
                return;

            try
            {
                var image = RenderComposite();

                BitmapEncoder encoder = Path.GetExtension(dialog.FileName).ToLowerInvariant() == ".jpg"
                    ? new JpegBitmapEncoder { QualityLevel = 92 }
                    : new PngBitmapEncoder();

                encoder.Frames.Add(BitmapFrame.Create(image));

                using (var stream = File.Create(dialog.FileName))
                    encoder.Save(stream);

                Toast.Show("已保存", _physLeft, _physTop);
            }
            catch (Exception ex)
            {
                Toast.Show("保存失败：" + ex.Message, _physLeft, _physTop);
            }
        }

        private void ZoomIn_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom * 1.1);

        private void ZoomOut_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom / 1.1);

        private void ActualSize_Click(object sender, RoutedEventArgs e) => SetZoom(1.0);

        private void Topmost_Click(object sender, RoutedEventArgs e)
        {
            Topmost = TopmostItem.IsChecked;
        }

        private void About_Click(object sender, RoutedEventArgs e) => ShowAboutWindow();

        /// <summary>
        /// 滚动截图：取当前这张贴图占的屏幕矩形，先撤掉贴图（否则抓到的是自己），
        /// 再在原地套一圈框、右侧开预览，往下滚就会自动拼长图。
        /// </summary>
        private void ScrollItem_Click(object sender, RoutedEventArgs e)
        {
            var width = (int)Math.Max(40, Math.Round(_source.PixelWidth * _zoom));
            var height = (int)Math.Max(40, Math.Round(_source.PixelHeight * _zoom));
            var region = new System.Drawing.Rectangle(
                (int)Math.Round(_physLeft), (int)Math.Round(_physTop), width, height);

            Close();
            Dispatcher.BeginInvoke(new Action(() => ScrollCapture.Start(region)),
                System.Windows.Threading.DispatcherPriority.Background);
        }

        /// <summary>
        /// 自动定时截图：取这张贴图占的屏幕矩形，撤掉贴图后以这块区域为基准定时连拍。
        /// 区域固定成这张图的大小，不再拍整块屏幕；间隔/张数/保存目录走设置。
        /// </summary>
        private void AutoShotItem_Click(object sender, RoutedEventArgs e)
        {
            var region = CurrentRegion();

            Close();
            Dispatcher.BeginInvoke(new Action(() => App.StartAutoShotAt(region)),
                System.Windows.Threading.DispatcherPriority.Background);
        }

        /// <summary>
        /// 自动点击截图：区域同上；点击点由用户按滚轮现场指定（可以落在区域外的按钮上）。
        /// 每轮在点击点代点一下、等画面更新、再拍一张，共点 N 次。
        /// </summary>
        private void ClickShotItem_Click(object sender, RoutedEventArgs e)
        {
            var region = CurrentRegion();

            Close();
            Dispatcher.BeginInvoke(new Action(() => App.StartClickShotAt(region)),
                System.Windows.Threading.DispatcherPriority.Background);
        }

        /// <summary>这张贴图当前在屏幕上占的物理矩形。</summary>
        private System.Drawing.Rectangle CurrentRegion()
        {
            var width = (int)Math.Max(40, Math.Round(_source.PixelWidth * _zoom));
            var height = (int)Math.Max(40, Math.Round(_source.PixelHeight * _zoom));
            return new System.Drawing.Rectangle(
                (int)Math.Round(_physLeft), (int)Math.Round(_physTop), width, height);
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        /// <summary>打开设置窗口的回调，由 App 启动时注入；缺失插件弹窗的「打开设置」走这里。</summary>
        public static Action OpenSettings;

        private static AboutWindow _aboutWindow;

        /// <summary>全局只开一个「关于」窗口，重复点只把它提到前面。</summary>
        internal static void ShowAboutWindow()
        {
            if (_aboutWindow != null)
            {
                _aboutWindow.Activate();
                _aboutWindow.Focus();
                return;
            }

            var window = new AboutWindow();
            _aboutWindow = window;
            window.Closed += (s, e) =>
            {
                if (ReferenceEquals(_aboutWindow, window))
                    _aboutWindow = null;
            };
            window.Show();
        }
    }
}

