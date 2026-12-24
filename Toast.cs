using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace PinOCR
{
    /// <summary>轻量提示气泡，2 秒后自动消失，不抢焦点。</summary>
    internal static class Toast
    {
        private static int _offset;

        public static void Show(string text, double physX = double.NaN, double physY = double.NaN)
        {
            var label = new TextBlock
            {
                Text = text,
                Foreground = Brushes.White,
                FontSize = 13,
                FontFamily = new FontFamily("Microsoft YaHei UI"),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 460
            };

            var border = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(235, 31, 35, 40)),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(14, 9, 14, 9),
                Child = label
            };

            var window = new Window
            {
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                Topmost = true,
                ShowInTaskbar = false,
                ResizeMode = ResizeMode.NoResize,
                SizeToContent = SizeToContent.WidthAndHeight,
                Content = border
            };

            var anchorX = double.IsNaN(physX) ? Native.GetCursorPosition().X : physX;
            var anchorY = double.IsNaN(physY) ? Native.GetCursorPosition().Y : physY;

            _offset = (_offset + 1) % 4;

            window.Loaded += (s, e) =>
            {
                var hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero)
                    return;

                var scale = Native.GetScaleForPoint(anchorX, anchorY);
                if (scale <= 0)
                    scale = 1.0;

                var width = (int)Math.Ceiling(window.ActualWidth * scale);
                var height = (int)Math.Ceiling(window.ActualHeight * scale);
                var x = (int)Math.Round(anchorX) + 16;
                var y = (int)Math.Round(anchorY) + 40 + _offset * (height + 6);

                var monitor = Native.GetMonitorBounds(new Native.POINT { X = (int)anchorX, Y = (int)anchorY });
                if (x + width > monitor.Right)
                    x = Math.Max(monitor.Left + 8, monitor.Right - width - 8);
                if (y + height > monitor.Bottom)
                    y = Math.Max(monitor.Top + 8, monitor.Bottom - height - 8);

                Native.SetWindowPos(hwnd, IntPtr.Zero, x, y, width, height,
                    Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
            };

            window.Show();

            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2200) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                window.Close();
            };
            timer.Start();
        }
    }
}
