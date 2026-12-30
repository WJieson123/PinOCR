using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PinOCR
{
    /// <summary>「关于」窗口：作者、版本、许可协议、历史修订记录。</summary>
    internal sealed class AboutWindow : Window
    {
        private static readonly Brush TextBrush = new SolidColorBrush(Color.FromRgb(0x1F, 0x23, 0x28));
        private static readonly Brush MutedBrush = new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80));
        private static readonly Brush AccentBrush = new SolidColorBrush(Color.FromRgb(0x3B, 0x9E, 0xFF));
        private static readonly Brush LineBrush = new SolidColorBrush(Color.FromRgb(0xE4, 0xE9, 0xF1));

        public AboutWindow()
        {
            Title = "关于 " + AboutInfo.ProductName;
            Width = 680;
            Height = 580;
            MinWidth = 560;
            MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Topmost = true;                     // 贴图窗口本身置顶，关于窗口要盖在它上面
            Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF9, 0xFC));
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            SnapsToDevicePixels = true;
            UseLayoutRounding = true;

            var root = new Grid { Margin = new Thickness(0) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            root.Children.Add(BuildHeader());

            var tabs = BuildTabs();
            Grid.SetRow(tabs, 1);
            root.Children.Add(tabs);

            var footer = BuildFooter();
            Grid.SetRow(footer, 2);
            root.Children.Add(footer);

            Content = root;
        }

        private UIElement BuildHeader()
        {
            var panel = new StackPanel { Margin = new Thickness(20, 18, 20, 16) };

            var top = new StackPanel { Orientation = Orientation.Horizontal };

            var badge = new Border
            {
                Width = 54,
                Height = 54,
                CornerRadius = new CornerRadius(27),
                Background = AccentBrush,
                VerticalAlignment = VerticalAlignment.Top
            };
            badge.Child = new TextBlock
            {
                Text = "字",
                Foreground = Brushes.White,
                FontSize = 26,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            top.Children.Add(badge);

            var lines = new StackPanel { Margin = new Thickness(14, 0, 0, 0) };

            var nameRow = new StackPanel { Orientation = Orientation.Horizontal };
            nameRow.Children.Add(new TextBlock
            {
                Text = AboutInfo.ProductName,
                FontSize = 21,
                FontWeight = FontWeights.Bold,
                Foreground = TextBrush
            });
            nameRow.Children.Add(new TextBlock
            {
                Text = AboutInfo.ProductCode,
                FontSize = 12,
                Foreground = MutedBrush,
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Bottom
            });
            lines.Children.Add(nameRow);

            lines.Children.Add(new TextBlock
            {
                Text = AboutInfo.Tagline,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = AccentBrush,
                Margin = new Thickness(0, 6, 0, 0)
            });
            lines.Children.Add(new TextBlock
            {
                Text = "版本 " + AboutInfo.Version + "　·　构建 " + AboutInfo.BuildStamp + "　·　单文件绿色版（不联网、不上传图片）",
                FontSize = 12.5,
                Foreground = MutedBrush,
                Margin = new Thickness(0, 4, 0, 0)
            });

            var authorRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            authorRow.Children.Add(new TextBlock
            {
                Text = "作者 ",
                FontSize = 12.5,
                Foreground = TextBrush,
                VerticalAlignment = VerticalAlignment.Center
            });

            // 作者名可点：弹出赞赏码（自愿赞助，不影响授权）
            var author = new TextBlock
            {
                Text = AboutInfo.Author,
                FontSize = 12.5,
                Foreground = TextBrush,
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = "点一下看赞赏码（自愿赞助，不影响任何功能与授权）",
                VerticalAlignment = VerticalAlignment.Center,
                TextDecorations = TextDecorations.Underline
            };
            author.MouseLeftButtonUp += (s, e) => ShowDonate();
            authorRow.Children.Add(author);

            // 名字后面挂一个「赞赏」小标签，比纯下划线更容易被发现，也说明这一下是干嘛的
            var donateTag = new Border
            {
                Margin = new Thickness(6, 0, 0, 0),
                Padding = new Thickness(6, 1, 6, 1),
                CornerRadius = new CornerRadius(3),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xB0, 0x3A)),
                Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF6, 0xE6)),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = "点一下看赞赏码（自愿赞助，不影响任何功能与授权）",
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "赞赏",
                    FontSize = 11.5,
                    Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0x6A, 0x00))
                }
            };
            donateTag.MouseLeftButtonUp += (s, e) => ShowDonate();
            authorRow.Children.Add(donateTag);

            var mail = new TextBlock
            {
                Text = "　·　" + AboutInfo.Email,
                FontSize = 12.5,
                Foreground = AccentBrush,
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = "点一下复制邮箱",
                TextDecorations = TextDecorations.Underline,
                VerticalAlignment = VerticalAlignment.Center
            };
            mail.MouseLeftButtonUp += (s, e) => CopyText(AboutInfo.Email, "作者邮箱已复制");
            authorRow.Children.Add(mail);
            lines.Children.Add(authorRow);

            top.Children.Add(lines);
            panel.Children.Add(top);

            panel.Children.Add(new TextBlock
            {
                Text = AboutInfo.Summary,
                FontSize = 12.5,
                LineHeight = 20,
                Foreground = new SolidColorBrush(Color.FromRgb(0x3A, 0x41, 0x4C)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 12, 0, 0)
            });

            // 单机版不内置更新检查：点这里在浏览器打开最新 Release 页，直接下载 exe；旁挂源码仓库
            var linkRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 10, 0, 0) };
            linkRow.Children.Add(new TextBlock
            {
                Text = "开源与最新版本：",
                FontSize = 12.5,
                Foreground = TextBrush,
                VerticalAlignment = VerticalAlignment.Center
            });

            var releaseLink = new TextBlock
            {
                Text = "GitHub Releases · 最新版下载",
                FontSize = 12.5,
                Foreground = AccentBrush,
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = "在默认浏览器打开最新版本发布页，直接下载 exe",
                TextDecorations = TextDecorations.Underline,
                VerticalAlignment = VerticalAlignment.Center
            };
            releaseLink.MouseLeftButtonUp += (s, e) => OpenUrl(AboutInfo.LatestReleaseUrl);
            linkRow.Children.Add(releaseLink);

            var repoLink = new TextBlock
            {
                Text = "　·　源码仓库",
                FontSize = 12.5,
                Foreground = AccentBrush,
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = "在默认浏览器打开开源源码仓库",
                TextDecorations = TextDecorations.Underline,
                VerticalAlignment = VerticalAlignment.Center
            };
            repoLink.MouseLeftButtonUp += (s, e) => OpenUrl(AboutInfo.RepoUrl);
            linkRow.Children.Add(repoLink);

            panel.Children.Add(linkRow);

            var host = new Border
            {
                Background = Brushes.White,
                BorderBrush = LineBrush,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = panel
            };

            return host;
        }

        private UIElement BuildTabs()
        {
            var tabs = new TabControl
            {
                Margin = new Thickness(16, 12, 16, 8),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                FontSize = 12.5
            };

            var licenseTab = new TabItem { Header = "通用免费许可协议", Content = BuildLicense() };
            var historyTab = new TabItem { Header = "历史修订记录", Content = BuildHistory() };

            tabs.Items.Add(licenseTab);
            tabs.Items.Add(historyTab);
            tabs.SelectedIndex = 0;

            return tabs;
        }

        private UIElement BuildLicense()
        {
            var box = new TextBox
            {
                Text = AboutInfo.License,
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                BorderThickness = new Thickness(0),
                Background = Brushes.White,
                Foreground = new SolidColorBrush(Color.FromRgb(0x2B, 0x31, 0x3A)),
                FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"),
                FontSize = 12.5,
                Padding = new Thickness(12, 10, 12, 10),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };

            return new Border
            {
                Background = Brushes.White,
                BorderBrush = LineBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Margin = new Thickness(2),
                Child = box
            };
        }

        private UIElement BuildHistory()
        {
            var stack = new StackPanel { Margin = new Thickness(14, 10, 14, 14) };

            foreach (var revision in AboutInfo.History)
            {
                var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 2) };

                head.Children.Add(new TextBlock
                {
                    Text = "v" + revision.Version,
                    FontSize = 13,
                    FontWeight = FontWeights.Bold,
                    Foreground = AccentBrush
                });

                head.Children.Add(new TextBlock
                {
                    Text = "　" + revision.Date,
                    FontSize = 12,
                    Foreground = MutedBrush,
                    VerticalAlignment = VerticalAlignment.Center
                });

                stack.Children.Add(head);

                stack.Children.Add(new TextBlock
                {
                    Text = revision.Notes,
                    FontSize = 12.5,
                    LineHeight = 19,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x3A, 0x41, 0x4C)),
                    TextWrapping = TextWrapping.Wrap
                });

                stack.Children.Add(new Border
                {
                    Height = 1,
                    Background = LineBrush,
                    Margin = new Thickness(0, 10, 0, 0)
                });
            }

            var scroll = new ScrollViewer
            {
                Content = stack,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Background = Brushes.White
            };

            return new Border
            {
                Background = Brushes.White,
                BorderBrush = LineBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Margin = new Thickness(2),
                Child = scroll
            };
        }

        private UIElement BuildFooter()
        {
            var panel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(16, 6, 18, 14)
            };

            panel.Children.Add(MakeButton("复制作者邮箱", false, (s, e) => CopyText(AboutInfo.Email, "作者邮箱已复制")));
            panel.Children.Add(MakeButton("复制许可协议", false,
                (s, e) => CopyText(AboutInfo.License, "许可协议全文已复制")));
            panel.Children.Add(MakeButton("确定", true, (s, e) => Close()));

            var copyright = new TextBlock
            {
                Text = "© 2026 " + AboutInfo.Author + "　保留署名权",
                FontSize = 11.5,
                Foreground = MutedBrush,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(20, 6, 0, 14)
            };

            var grid = new Grid();
            grid.Children.Add(copyright);
            grid.Children.Add(panel);
            return grid;
        }

        private static Button MakeButton(string text, bool accent, RoutedEventHandler click)
        {
            var button = new Button
            {
                Content = text,
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };

            var key = accent ? "AccentButton" : "PlainButton";
            if (Application.Current != null && Application.Current.TryFindResource(key) is Style style)
                button.Style = style;

            button.Click += click;
            return button;
        }

        /// <summary>点作者名/「赞赏」标签：弹出赞赏码。</summary>
        private void ShowDonate()
        {
            var donate = new DonateWindow { Owner = this };
            donate.ShowDialog();
        }

        /// <summary>在默认浏览器打开链接；单机版不内置联网，链接只在用户点击时才发起。</summary>
        private static void OpenUrl(string url)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = url,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                Toast.Show("打开链接失败：" + ex.Message);
            }
        }

        private static void CopyText(string text, string doneMessage)
        {
            try
            {
                if (ClipboardHelper.SetText(text))
                {
                    Toast.Show(doneMessage);
                    return;
                }
            }
            catch
            {
            }

            try
            {
                System.Windows.Clipboard.SetText(text);
                Toast.Show(doneMessage);
            }
            catch (Exception ex)
            {
                Toast.Show("复制失败：" + ex.Message);
            }
        }
    }
}
