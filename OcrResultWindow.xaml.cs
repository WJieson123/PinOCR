using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Point = System.Windows.Point;

namespace PinOCR
{
    /// <summary>
    /// 识别结果窗口：像微信截图识字那样，在图片对应位置标出每一行文字。
    /// 单击选一个字，按住拖动在行内连续选字、也可跨行连续选；选中的文字显示在下方并自动复制。
    /// </summary>
    public partial class OcrResultWindow : Window
    {
        private const double MaxStageWidth = 940;
        private const double MaxStageHeight = 560;

        // 未选中：几乎透明的一层，只让你看见"这里有一行字"；选中：微信那种蓝色高亮
        private static readonly Brush BandIdle = new SolidColorBrush(Color.FromArgb(0x16, 0x3B, 0x9E, 0xFF));
        private static readonly Brush BandIdleEdge = new SolidColorBrush(Color.FromArgb(0x33, 0x3B, 0x9E, 0xFF));
        private static readonly Brush BandPick = new SolidColorBrush(Color.FromArgb(0x5A, 0x3B, 0x9E, 0xFF));
        private static readonly Brush BandPickEdge = new SolidColorBrush(Color.FromRgb(0x3B, 0x9E, 0xFF));

        private readonly OcrOutcome _outcome;
        private readonly List<OcrLineBox> _boxes = new List<OcrLineBox>();
        private readonly List<Border> _bands = new List<Border>();
        private readonly List<Rect> _bandRects = new List<Rect>();
        private readonly List<Border> _charHighlights = new List<Border>();

        private double _scale = 1.0;
        private bool _dragging;
        private OcrTextSelect.Hit _anchor;
        private OcrTextSelect.Hit _caret;

        internal OcrResultWindow(OcrOutcome outcome, bool copiedToClipboard)
        {
            InitializeComponent();

            _outcome = outcome;
            BuildStage();

            var info = "识别 " + outcome.LineCount + " 行 · 耗时 " + outcome.ElapsedMs + " ms · 引擎 " + outcome.EngineTag;
            if (outcome.Scale > 0 && Math.Abs(outcome.Scale - 1.0) > 0.02)
                info += " · 预处理缩放 ×" + outcome.Scale.ToString("0.0");
            info += copiedToClipboard ? " · 全文已复制到剪贴板" : " · 未能自动复制，请手动框选";

            InfoText.Text = info;
            CopyAllButton.Content = copiedToClipboard ? "再次复制全文" : "复制全部文字";

            // 新手模式关掉后，快捷键提示不再显示（InfoText 是结果反馈，照常保留）
            if (!Tips.Enabled)
                HintText.Visibility = Visibility.Collapsed;

            if (_boxes.Count == 0)
                HintText.Text = "这张图里没识别到文字";

            Loaded += (s, e) => FitWindowToStage();
        }

        private void BuildStage()
        {
            var image = _outcome.Image;
            if (image == null)
                return;

            BaseImage.Source = image;

            var width = image.Width > 0 ? image.Width : image.PixelWidth;
            var height = image.Height > 0 ? image.Height : image.PixelHeight;

            _scale = Math.Min(1.0, Math.Min(MaxStageWidth / Math.Max(1.0, width), MaxStageHeight / Math.Max(1.0, height)));
            if (_scale <= 0 || double.IsNaN(_scale) || double.IsInfinity(_scale))
                _scale = 1.0;

            Stage.Width = Math.Max(1, Math.Round(width * _scale));
            Stage.Height = Math.Max(1, Math.Round(height * _scale));

            if (_outcome.Lines != null)
                _boxes.AddRange(_outcome.Lines);

            foreach (var box in _boxes)
            {
                var band = new Border
                {
                    Background = BandIdle,
                    BorderBrush = BandIdleEdge,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(2),
                    IsHitTestVisible = false,
                    Tag = box
                };

                var left = Math.Max(0, box.X * _scale - 1);
                var top = Math.Max(0, box.Y * _scale - 1);
                band.Width = Math.Max(4, box.W * _scale + 2);
                band.Height = Math.Max(6, box.H * _scale + 2);
                Canvas.SetLeft(band, left);
                Canvas.SetTop(band, top);

                Overlay.Children.Add(band);
                _bands.Add(band);
                _bandRects.Add(new Rect(left, top, band.Width, band.Height));
            }
        }

        private void FitWindowToStage()
        {
            if (Stage.Width <= 0 || Stage.Height <= 0)
                return;

            var work = SystemParameters.WorkArea;
            var targetWidth = Math.Min(work.Width - 60, Stage.Width + 34);
            var targetHeight = Math.Min(work.Height - 60, Stage.Height + 232);

            Width = Math.Max(MinWidth, targetWidth);
            Height = Math.Max(MinHeight, targetHeight);
            Left = work.Left + (work.Width - Width) / 2;
            Top = work.Top + (work.Height - Height) / 2;
        }

        private void Overlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            Log.Write("sel down at " + e.GetPosition(Overlay));
            ClearPicked();

            _dragging = true;
            var hit = OcrTextSelect.HitTest(_boxes, _bandRects, e.GetPosition(Overlay));
            _anchor = hit;
            _caret = hit;
            if (hit != null)
                RefreshSelection();

            Overlay.CaptureMouse();
            e.Handled = true;
        }

        private void Overlay_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragging)
                return;

            var hit = OcrTextSelect.HitTest(_boxes, _bandRects, e.GetPosition(Overlay));
            if (hit == null)
                return;

            _caret = hit;
            RefreshSelection();
        }

        private void Overlay_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            Log.Write("sel up: dragging=" + _dragging + " pos=" + e.GetPosition(Overlay));
            if (!_dragging)
                return;

            _dragging = false;
            Overlay.ReleaseMouseCapture();

            var hit = OcrTextSelect.HitTest(_boxes, _bandRects, e.GetPosition(Overlay));
            if (hit != null)
                _caret = hit;

            if (!OcrTextSelect.HasSelection(_anchor, _caret))
            {
                HintText.Text = "这里没有文字，点到字上再选；拖动可连续选字、跨行选择";
                PreviewBox.Text = "（没有选中文字）";
                return;
            }

            ShowPicked();
        }

        /// <summary>重画选中高亮：行底纹保持淡色，选中的字逐个铺蓝底。</summary>
        private void RefreshSelection()
        {
            foreach (var hl in _charHighlights)
                Overlay.Children.Remove(hl);
            _charHighlights.Clear();

            for (var i = 0; i < _bands.Count; i++)
            {
                _bands[i].Background = BandIdle;
                _bands[i].BorderBrush = BandIdleEdge;
                _bands[i].BorderThickness = new Thickness(1);
            }

            if (!OcrTextSelect.HasSelection(_anchor, _caret))
                return;

            var start = Flat(_anchor);
            var end = Flat(_caret);
            if (start > end)
                (start, end) = (end, start);

            var flat = 0;
            for (var i = 0; i < _boxes.Count; i++)
            {
                var line = _boxes[i];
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
                    Overlay.Children.Add(hl);
                    _charHighlights.Add(hl);
                }

                // 有字被选中的这一行边框提亮一点
                _bands[i].BorderBrush = BandPickEdge;
            }
        }

        private int Flat(OcrTextSelect.Hit hit)
        {
            var idx = 0;
            for (var i = 0; i < hit.Line; i++)
                idx += _boxes[i].Text?.Length ?? 0;
            return idx + hit.Slot;
        }

        private void ClearPicked()
        {
            _anchor = null;
            _caret = null;
            RefreshSelection();
        }

        private string PickedText() => OcrTextSelect.SelectedText(_boxes, _anchor, _caret);

        private void ShowPicked()
        {
            var text = PickedText();
            Log.Write("show picked: chars=" + text.Length);
            PreviewBox.Text = text;

            if (string.IsNullOrWhiteSpace(text))
                return;

            var copied = TryCopy(text);
            Log.Write("copy result=" + copied);
            HintText.Text = copied
                ? "已选中 " + text.Length + " 字，已复制到剪贴板"
                : "已选中 " + text.Length + " 字，但剪贴板被占用，请点「复制全部文字」重试";
        }

        private static bool TryCopy(string text) => ClipboardHelper.SetText(text);

        private void CopyAll_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_outcome.Text))
                return;

            CopyAllButton.Content = TryCopy(_outcome.Text) ? "已复制" : "复制失败";
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);

            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.A && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                SelectAll();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.C && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                if (OcrTextSelect.HasSelection(_anchor, _caret))
                    ShowPicked();
                else
                    CopyAllButton.Content = TryCopy(_outcome.Text) ? "已复制" : "复制失败";
                e.Handled = true;
            }
        }

        private void SelectAll()
        {
            if (_boxes.Count == 0)
                return;

            var lastLine = _boxes.Count - 1;
            var lastSlot = (_boxes[lastLine].Text?.Length ?? 1) - 1;
            _anchor = new OcrTextSelect.Hit { Line = 0, Slot = 0 };
            _caret = new OcrTextSelect.Hit { Line = lastLine, Slot = Math.Max(0, lastSlot) };
            RefreshSelection();
            ShowPicked();
        }
    }
}
