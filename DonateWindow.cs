using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PinOCR
{
    /// <summary>
    /// 「赞赏支持」弹窗：展示作者放在 docs\donate\alipay.png 的收款码。
    /// 纯自愿赞助，和功能、授权完全无关，措辞上不能说成"付费解锁"。
    /// 图片编进 exe 资源（csproj 里 &lt;Resource&gt;），运行时不依赖任何外部文件。
    /// </summary>
    internal sealed class DonateWindow : Window
    {
        // 用程序集限定的 pack 形式，不依赖 Application.ResourceAssembly 是谁（离屏渲染、插件宿主下也能定位到）
        private const string ImageUri = "pack://application:,,,/PinOCR;component/docs/donate/alipay.png";

        public DonateWindow()
        {
            Title = "赞赏支持 " + AboutInfo.ProductName;
            Width = 340;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Topmost = true;
            Background = Brushes.White;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            SnapsToDevicePixels = true;

            var root = new StackPanel { Margin = new Thickness(18, 16, 18, 14) };

            root.Children.Add(new TextBlock
            {
                Text = "赞赏支持",
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x1E, 0x25, 0x30))
            });

            root.Children.Add(new TextBlock
            {
                Text = "如果这个小工具帮到了你，可以扫码请作者喝杯咖啡。",
                FontSize = 12.5,
                LineHeight = 19,
                Margin = new Thickness(0, 6, 0, 2),
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Color.FromRgb(0x5A, 0x63, 0x70))
            });

            root.Children.Add(new TextBlock
            {
                Text = "赞助完全自愿，不影响任何功能，也不改变许可协议。",
                FontSize = 12.5,
                LineHeight = 19,
                Margin = new Thickness(0, 0, 0, 10),
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Color.FromRgb(0x5A, 0x63, 0x70))
            });

            // 二维码：白底 + 细边框，等比缩到 236 宽
            var frame = new Border
            {
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xD2, 0xD6, 0xDC)),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8),
                Background = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            var bitmap = TryLoadImage();
            if (bitmap != null)
            {
                frame.Child = new Image
                {
                    Source = bitmap,
                    Width = 236,
                    Stretch = Stretch.Uniform,
                    SnapsToDevicePixels = true
                };
            }
            else
            {
                frame.Child = new TextBlock
                {
                    Text = "收款码图片未随程序打包，\n请直接联系作者：" + AboutInfo.Email,
                    FontSize = 12.5,
                    LineHeight = 20,
                    Padding = new Thickness(24, 40, 24, 40),
                    TextAlignment = TextAlignment.Center,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80))
                };
            }

            root.Children.Add(frame);

            root.Children.Add(new TextBlock
            {
                Text = "支付宝扫码　·　可备注「PinOCR」",
                FontSize = 12,
                Margin = new Thickness(0, 8, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x99, 0xA8))
            });

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0)
            };

            var copyMail = new Button
            {
                Content = "复制作者邮箱",
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(0, 0, 8, 0),
                FontSize = 12.5
            };
            copyMail.Click += (s, e) =>
            {
                try
                {
                    Clipboard.SetText(AboutInfo.Email);
                }
                catch
                {
                }
            };
            buttons.Children.Add(copyMail);

            var close = new Button
            {
                Content = "关闭",
                MinWidth = 72,
                Padding = new Thickness(10, 5, 10, 5),
                FontSize = 12.5,
                IsDefault = true,
                IsCancel = true
            };
            close.Click += (s, e) => Close();
            buttons.Children.Add(close);

            root.Children.Add(buttons);

            Content = root;

            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    Close();
                    e.Handled = true;
                }
            };
        }

        private static BitmapSource TryLoadImage()
        {
            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.UriSource = new Uri(ImageUri, UriKind.Absolute);
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch (Exception ex)
            {
                Log.Write("donate image load failed: " + ex.Message);
                return null;
            }
        }
    }
}
