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
    /// 识别结果窗口：像微信截图识字那样，在图片对应位置标出每一行文字，
    /// 拖动框选局部（或单击选一整行），选中的文字显示在下方并自动复制到剪贴板。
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
        private static readonly Brush RubberFill = new SolidColorBrush(Color.FromArgb(0x22, 0x3B, 0x9E, 0xFF));

        private readonly OcrOutcome _outcome;
        private readonly List<OcrLineBox> _boxes = new List<OcrLineBox>();
        private readonly List<Border> _bands = new List<Border>();
        private readonly Border _rubber;

        private double _scale = 1.0;
        private bool _dragging;
        private Point _start;
        private readonly List<int> _picked = new List<int>();

        internal OcrResultWindow(OcrOutcome outcome, bool copiedToClipboard)
        {
            InitializeComponent();

            _outcome = outcome;

            _rubber = new Border
            {
                BorderBrush = BandPickEdge,
                BorderThickness = new Thickness(1),
                Background = RubberFill,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };
            Overlay.Children.Add(_rubber);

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

                Canvas.SetLeft(band, Math.Max(0, box.X * _scale - 1));
                Canvas.SetTop(band, Math.Max(0, box.Y * _scale - 1));
                band.Width = Math.Max(4, box.W * _scale + 2);
                band.Height = Math.Max(6, box.H * _scale + 2);

                Overlay.Children.Add(band);
                _bands.Add(band);
            }

            // 橡皮筋框永远在最上层
            Overlay.Children.Remove(_rubber);
            Overlay.Children.Add(_rubber);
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
            _start = e.GetPosition(Overlay);
            _rubber.Visibility = Visibility.Collapsed;
            Overlay.CaptureMouse();
            e.Handled = true;
        }

        private void Overlay_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragging)
                return;

            var point = e.GetPosition(Overlay);
            var rect = Normalize(_start, point);

            Canvas.SetLeft(_rubber, rect.X);
            Canvas.SetTop(_rubber, rect.Y);
            _rubber.Width = Math.Max(1, rect.Width);
            _rubber.Height = Math.Max(1, rect.Height);
            _rubber.Visibility = Visibility.Visible;

            ApplySelection(rect);
        }

        private void Overlay_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            Log.Write("sel up: dragging=" + _dragging + " pos=" + e.GetPosition(Overlay));
            if (!_dragging)
                return;

            _dragging = false;
            Overlay.ReleaseMouseCapture();

            var point = e.GetPosition(Overlay);
            var rect = Normalize(_start, point);

            if (rect.Width < 4 && rect.Height < 4)
                ApplySelection(PickLineAt(point));
            else
                ApplySelection(rect);

            if (_picked.Count == 0)
            {
                HintText.Text = "这里没有文字，拖到文字上再松手；单击可选一整行";
                PreviewBox.Text = "（没有选中文字）";
                return;
            }

            _rubber.Visibility = Visibility.Collapsed;
            ShowPicked();
        }

        /// <summary>按位置挑出与矩形相交的文字行；相交即整行入选（行是复制的最小单位）。</summary>
        private void ApplySelection(Rect rect)
        {
            _picked.Clear();

            for (var i = 0; i < _bands.Count; i++)
            {
                var band = _bands[i];
                var bandRect = new Rect(Canvas.GetLeft(band), Canvas.GetTop(band), band.Width, band.Height);
                var hit = rect.Width <= 0 || rect.Height <= 0
                    ? bandRect.Contains(rect.X, rect.Y)
                    : bandRect.IntersectsWith(rect);

                if (hit)
                    _picked.Add(i);
            }

            RefreshBands();
        }

        private Rect PickLineAt(Point point)
        {
            foreach (var band in _bands)
            {
                var bandRect = new Rect(Canvas.GetLeft(band), Canvas.GetTop(band), band.Width, band.Height);
                if (bandRect.Contains(point))
                    return bandRect;
            }

            // 点在文字旁边一点也能选中最近的一行
            Border nearest = null;
            var best = 18.0;
            foreach (var band in _bands)
            {
                var cx = Canvas.GetLeft(band) + band.Width / 2;
                var cy = Canvas.GetTop(band) + band.Height / 2;
                var distance = Math.Sqrt((cx - point.X) * (cx - point.X) + (cy - point.Y) * (cy - point.Y));
                if (distance < best)
                {
                    best = distance;
                    nearest = band;
                }
            }

            return nearest == null
                ? new Rect(point.X, point.Y, 0, 0)
                : new Rect(Canvas.GetLeft(nearest), Canvas.GetTop(nearest), nearest.Width, nearest.Height);
        }

        private void RefreshBands()
        {
            for (var i = 0; i < _bands.Count; i++)
            {
                var band = _bands[i];
                var picked = _picked.Contains(i);

                band.Background = picked ? BandPick : BandIdle;
                band.BorderBrush = picked ? BandPickEdge : BandIdleEdge;
                band.BorderThickness = new Thickness(picked ? 1.5 : 1);
            }
        }

        private void ClearPicked()
        {
            _picked.Clear();
            RefreshBands();
            _rubber.Visibility = Visibility.Collapsed;
        }

        private string PickedText()
        {
            var builder = new StringBuilder();
            foreach (var index in _picked)
            {
                if (builder.Length > 0)
                    builder.AppendLine();
                builder.Append(_boxes[index].Text);
            }

            return builder.ToString();
        }

        private void ShowPicked()
        {
            var text = PickedText();
            Log.Write("show picked: count=" + _picked.Count + " chars=" + text.Length);
            PreviewBox.Text = text;

            if (string.IsNullOrWhiteSpace(text))
                return;

            var copied = TryCopy(text);
            Log.Write("copy result=" + copied);
            HintText.Text = copied
                ? "已选中 " + _picked.Count + " 行（共 " + text.Length + " 字），已复制到剪贴板"
                : "已选中 " + _picked.Count + " 行，但剪贴板被占用，请点「复制全部文字」重试";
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
                if (_picked.Count > 0)
                    ShowPicked();
                else
                    CopyAllButton.Content = TryCopy(_outcome.Text) ? "已复制" : "复制失败";
                e.Handled = true;
            }
        }

        private void SelectAll()
        {
            _picked.Clear();
            for (var i = 0; i < _boxes.Count; i++)
                _picked.Add(i);
            RefreshBands();
            ShowPicked();
        }

        private static Rect Normalize(Point a, Point b)
        {
            var x = Math.Min(a.X, b.X);
            var y = Math.Min(a.Y, b.Y);
            return new Rect(x, y, Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        }
    }
}
