using System;
using System.Collections.Generic;
using Rectangle = System.Drawing.Rectangle;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;

namespace PinOCR
{
    /// <summary>滚动截图里那个“框”：整窗对鼠标透明，只在选区外面画一圈，不遮也不吃滚轮。</summary>
    internal sealed class ScrollFrameWindow : Window
    {
        private const double Pad = 9;
        private const double HintHeight = 30;

        private static readonly Brush AccentBrush = new SolidColorBrush(Color.FromRgb(0x3B, 0x9E, 0xFF));
        private static readonly Brush ShadeBrush = new SolidColorBrush(Color.FromArgb(0x66, 0x10, 0x14, 0x18));

        public ScrollFrameWindow(Rectangle region, double scale, ScrollCapture owner)
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;          // 绝不抢焦点：底下那个窗口要保持“当前窗口”状态，滚轮才会真的滚
            ResizeMode = ResizeMode.NoResize;
            Focusable = false;
            IsHitTestVisible = false;
            SnapsToDevicePixels = true;
            UseLayoutRounding = true;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");

            if (scale <= 0)
                scale = 1.0;

            var regionW = region.Width / scale;
            var regionH = region.Height / scale;

            var monitor = Native.GetMonitorBounds(new Native.POINT { X = region.Left, Y = region.Top });

            // 顶部没地方放提示条时把提示放到框下面
            var hintAbove = region.Top / scale - (HintHeight + Pad) > monitor.Top / scale;
            var hintOffset = hintAbove ? HintHeight : 0;

            Width = regionW + Pad * 2;
            Height = regionH + Pad * 2 + HintHeight;
            Left = region.Left / scale - Pad;
            Top = region.Top / scale - Pad - hintOffset;

            var canvas = new Canvas
            {
                Width = Width,
                Height = Height,
                Background = Brushes.Transparent,
                IsHitTestVisible = false
            };
            Content = canvas;

            var top = Pad + hintOffset;
            var left = Pad;

            AddRect(canvas, 0, 0, Width, top, ShadeBrush);
            AddRect(canvas, 0, top + regionH, Width, Pad + (hintAbove ? 0 : HintHeight), ShadeBrush);
            AddRect(canvas, 0, top, Pad, regionH, ShadeBrush);
            AddRect(canvas, left + regionW, top, Pad, regionH, ShadeBrush);

            var outline = new Border
            {
                BorderBrush = AccentBrush,
                BorderThickness = new Thickness(2),
                Width = regionW + 4,
                Height = regionH + 4,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(outline, left - 2);
            Canvas.SetTop(outline, top - 2);
            canvas.Children.Add(outline);

            var hint = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x1F, 0x23, 0x28)),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(10, 4, 10, 4),
                IsHitTestVisible = false,
                Child = new TextBlock
                {
                    Text = "滚动截图：把鼠标放进框里，用滚轮往下滚，右边实时拼接 · 右侧面板可确认 / 保存 / 取消",
                    Foreground = Brushes.White,
                    FontSize = 12
                }
            };
            Canvas.SetLeft(hint, left);
            Canvas.SetTop(hint, hintAbove ? 3 : top + regionH + 3);
            canvas.Children.Add(hint);
        }

        private static void AddRect(Canvas canvas, double x, double y, double width, double height, Brush brush)
        {
            if (width <= 0 || height <= 0)
                return;

            var rect = new System.Windows.Shapes.Rectangle
            {
                Width = width,
                Height = height,
                Fill = brush,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(rect, x);
            Canvas.SetTop(rect, y);
            canvas.Children.Add(rect);
        }
    }

    /// <summary>滚动截图的右侧预览面板：边滚边长，下面三个按钮（确认 / 保存 / 取消）。</summary>
    internal sealed class ScrollPreviewWindow : Window
    {
        private static readonly Brush TextBrush = new SolidColorBrush(Color.FromRgb(0x1F, 0x23, 0x28));
        private static readonly Brush MutedBrush = new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80));
        private static readonly Brush LineBrush = new SolidColorBrush(Color.FromRgb(0xE4, 0xE9, 0xF1));

        private readonly ScrollCapture _owner;
        private readonly StackPanel _stack;
        private readonly ScrollViewer _scroll;
        private readonly TextBlock _status;
        private readonly TextBlock _hint;

        private const double PanelWidth = 336;

        public ScrollPreviewWindow(ScrollCapture owner, Rectangle region, double scale)
        {
            _owner = owner;

            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;          // 同样不抢焦点；点一下面板才激活（用于 Esc）
            ResizeMode = ResizeMode.NoResize;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            SnapsToDevicePixels = true;
            UseLayoutRounding = true;

            var card = new Border
            {
                Background = Brushes.White,
                BorderBrush = LineBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    BlurRadius = 16,
                    ShadowDepth = 2,
                    Opacity = 0.18,
                    Color = Colors.Black
                }
            };

            var root = new DockPanel { Margin = new Thickness(12) };

            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            header.Children.Add(new TextBlock
            {
                Text = "滚动截图 · 预览",
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextBrush
            });
            _hint = new TextBlock
            {
                Text = "框内滚动滚轮，这里会跟着变长",
                FontSize = 11.5,
                Foreground = MutedBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 0)
            };
            header.Children.Add(_hint);
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            var footer = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            _status = new TextBlock
            {
                Text = "等待滚动…",
                FontSize = 11.5,
                Foreground = MutedBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            };
            footer.Children.Add(_status);

            var buttons = new Grid();
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var confirm = new Button
            {
                Content = "确认贴图",
                Style = (Style)Application.Current.Resources["AccentButton"],
                Margin = new Thickness(0, 0, 8, 0)
            };
            confirm.Click += (s, e) => _owner.Confirm();
            buttons.Children.Add(confirm);

            var save = new Button
            {
                Content = "保存…",
                Style = (Style)Application.Current.Resources["PlainButton"],
                Margin = new Thickness(0, 0, 8, 0)
            };
            save.Click += (s, e) => SaveClick();
            Grid.SetColumn(save, 2);
            buttons.Children.Add(save);

            var cancel = new Button
            {
                Content = "取消",
                Style = (Style)Application.Current.Resources["PlainButton"]
            };
            cancel.Click += (s, e) =>
            {
                _owner.Close();
                Toast.Show("已取消滚动截图");
            };
            Grid.SetColumn(cancel, 3);
            buttons.Children.Add(cancel);

            footer.Children.Add(buttons);
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            _stack = new StackPanel { Background = new SolidColorBrush(Color.FromRgb(0xF3, 0xF5, 0xF8)) };
            _scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = _stack,
                Padding = new Thickness(0)
            };
            root.Children.Add(_scroll);

            card.Child = root;
            Content = card;

            if (scale <= 0)
                scale = 1.0;

            var monitor = Native.GetMonitorBounds(new Native.POINT { X = region.Left, Y = region.Top });
            var leftPx = region.Right + 14;
            if (leftPx + PanelWidth * scale > monitor.Right)
                leftPx = (int)Math.Round(region.Left - (PanelWidth + 14) * scale - 14);
            if (leftPx < monitor.Left + 8)
                leftPx = (int)Math.Round(Math.Max(monitor.Left + 8, monitor.Right - (PanelWidth + 16) * scale));

            Width = PanelWidth;
            Height = Math.Max(360, Math.Min(760, region.Height / scale + 170));
            Left = leftPx / scale;

            var topPx = region.Top;
            var maxTop = monitor.Bottom - Height * scale - 8;
            if (topPx > maxTop)
                topPx = (int)Math.Max(monitor.Top + 8, maxTop);
            Top = topPx / scale;

            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    _owner.Close();
                    e.Handled = true;
                }
            };

            // 面板默认不抢焦点；点一下才激活，之后 Esc 才有效（按钮本身点击即用）
            MouseLeftButtonDown += (s, e) =>
            {
                try { Activate(); } catch { }
            };
        }

        public void AddSegment(BitmapSource segment)
        {
            var image = new Image
            {
                Source = segment,
                Stretch = Stretch.Uniform,
                Width = PanelWidth - 28,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0)
            };
            _stack.Children.Add(image);
            _scroll.ScrollToEnd();
        }

        public void UpdateStatus()
        {
            if (_status != null)
                _status.Text = _owner.Describe();
        }

        public void SetHint(string text)
        {
            if (_hint != null)
                _hint.Text = text;
        }

        private void SaveClick()
        {
            var dialog = new SaveFileDialog
            {
                Title = "保存滚动截图",
                Filter = "PNG 图片 (*.png)|*.png",
                FileName = "滚动截图_" + DateTime.Now.ToString("yyyyMMdd_HHmmss")
            };

            if (dialog.ShowDialog() == true)
                _owner.SaveTo(dialog.FileName);
        }
    }
}

