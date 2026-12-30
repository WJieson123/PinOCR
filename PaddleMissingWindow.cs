using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PinOCR
{
    /// <summary>
    /// 选了 Paddle 内核但外置插件缺失时的引导弹窗：给出「打开设置 / 下载插件」两个出路，
    /// 任一按钮点击后弹窗即关闭；Esc 也可关闭。识别本身已自动回退 Windows 内核。
    /// </summary>
    internal sealed class PaddleMissingWindow : Window
    {
        private static readonly Brush TextBrush = new SolidColorBrush(Color.FromRgb(0x1F, 0x23, 0x28));
        private static readonly Brush MutedBrush = new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80));
        private static readonly Brush AccentBrush = new SolidColorBrush(Color.FromRgb(0x3B, 0x9E, 0xFF));

        public PaddleMissingWindow(Action openSettings)
        {
            Title = "缺少 PaddleOCR 插件";
            Width = 420;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Topmost = true;
            Background = Brushes.White;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");

            var root = new StackPanel { Margin = new Thickness(20, 18, 20, 18) };

            var title = new TextBlock
            {
                Text = "没找到 PaddleOCR 插件",
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextBrush
            };
            root.Children.Add(title);

            var body = new TextBlock
            {
                Text = "当前选了 Paddle 内核（更准），但外置组件还没放到程序目录。\n已暂时用 Windows 内核识别；装上插件后即可用 Paddle。",
                FontSize = 12.5,
                Foreground = MutedBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 10, 0, 0)
            };
            root.Children.Add(body);

            // 固定下载地址：独立于版本 Release，后续不再变动
            var urlLink = new TextBlock
            {
                Text = AboutInfo.PaddlePluginUrl,
                FontSize = 12,
                Foreground = AccentBrush,
                TextDecorations = System.Windows.TextDecorations.Underline,
                Cursor = System.Windows.Input.Cursors.Hand,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 12, 0, 0),
                ToolTip = "点击在浏览器打开下载地址"
            };
            urlLink.MouseLeftButtonUp += (s, e) => OpenUrl(AboutInfo.PaddlePluginUrl);
            root.Children.Add(urlLink);

            var hint = new TextBlock
            {
                Text = "下载后解压出 PaddleOCR 文件夹，放到 PinOCR.exe 同级目录；也可以在设置里手动指定组件目录。",
                FontSize = 11.5,
                Foreground = MutedBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0)
            };
            root.Children.Add(hint);

            var buttons = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 18, 0, 0)
            };

            var close = new Button
            {
                Content = "关闭",
                MinWidth = 72,
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(0, 0, 8, 0),
                FontSize = 12.5,
                IsCancel = true
            };
            close.Click += (s, e) => Close();
            buttons.Children.Add(close);

            var settings = new Button
            {
                Content = "打开设置",
                MinWidth = 72,
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(0, 0, 8, 0),
                FontSize = 12.5
            };
            settings.Click += (s, e) =>
            {
                Close();
                openSettings?.Invoke();
            };
            buttons.Children.Add(settings);

            var download = new Button
            {
                Content = "下载插件",
                MinWidth = 72,
                Padding = new Thickness(10, 5, 10, 5),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                Background = AccentBrush,
                BorderThickness = new Thickness(0),
                IsDefault = true
            };
            download.Click += (s, e) =>
            {
                Close();
                OpenUrl(AboutInfo.PaddlePluginUrl);
            };
            buttons.Children.Add(download);

            root.Children.Add(buttons);
            Content = root;

            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Escape)
                {
                    Close();
                    e.Handled = true;
                }
            };
        }

        private static void OpenUrl(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Log.Write("open paddle plugin url failed: " + ex.Message);
            }
        }
    }
}
