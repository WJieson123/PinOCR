using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PinOCR
{
    /// <summary>
    /// 「使用说明」窗口。原来是一大段 MessageBox 纯文本，挤在一起很难读；
    /// 这里改成卡片分区（快速上手 / 快捷键 / 截图之后 / 贴图窗口 / 批注 / 识别）+ 表格排版，
    /// 顶部还放了「新手模式」开关（默认开），关掉后软件里的操作提示就不再弹。
    /// </summary>
    internal sealed class HelpWindow : Window
    {
        private static readonly Brush TextBrush = new SolidColorBrush(Color.FromRgb(0x1F, 0x23, 0x28));
        private static readonly Brush MutedBrush = new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80));
        private static readonly Brush AccentBrush = new SolidColorBrush(Color.FromRgb(0x3B, 0x9E, 0xFF));
        private static readonly Brush LineBrush = new SolidColorBrush(Color.FromRgb(0xE4, 0xE9, 0xF1));
        private static readonly Brush SoftBrush = new SolidColorBrush(Color.FromRgb(0xF2, 0xF6, 0xFD));
        private static readonly Brush WarnBrush = new SolidColorBrush(Color.FromRgb(0xC2, 0x41, 0x0C));

        private readonly Action<bool> _setNewbie;

        public HelpWindow(Settings settings, Action<bool> setNewbie, Action openHotkeys, Action openAbout, IList<string> hotkeyNotes)
        {
            _setNewbie = setNewbie;

            Title = "使用说明 · " + AboutInfo.ProductName;
            Width = 900;
            Height = 730;
            MinWidth = 720;
            MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Topmost = true;
            ShowInTaskbar = false;
            Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF9, 0xFC));
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            SnapsToDevicePixels = true;
            UseLayoutRounding = true;

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            root.Children.Add(BuildHeader(settings));

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(20, 4, 14, 4)
            };
            scroll.Content = BuildBody(settings);
            Grid.SetRow(scroll, 1);
            root.Children.Add(scroll);

            var footer = BuildFooter(openHotkeys, openAbout, hotkeyNotes);
            Grid.SetRow(footer, 2);
            root.Children.Add(footer);

            Content = root;
        }

        // ---- 头部 ----

        private UIElement BuildHeader(Settings settings)
        {
            var grid = new Grid { Margin = new Thickness(20, 18, 20, 14) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var badge = new Border
            {
                Width = 46,
                Height = 46,
                CornerRadius = new CornerRadius(23),
                Background = AccentBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 14, 0),
                Child = new TextBlock
                {
                    Text = "字",
                    Foreground = Brushes.White,
                    FontSize = 22,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            grid.Children.Add(badge);

            var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titles.Children.Add(new TextBlock
            {
                Text = "使用说明",
                FontSize = 19,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextBrush
            });
            titles.Children.Add(new TextBlock
            {
                Text = AboutInfo.Tagline,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = AccentBrush,
                Margin = new Thickness(0, 4, 0, 0)
            });
            titles.Children.Add(new TextBlock
            {
                Text = "版本 " + AboutInfo.Version + "　·　框选截图 → 贴到屏幕 → 圈画批注 / 框选识字（离线 OCR）",
                FontSize = 12,
                Foreground = MutedBrush,
                Margin = new Thickness(0, 4, 0, 0)
            });
            Grid.SetColumn(titles, 1);
            grid.Children.Add(titles);

            var newbie = new Border
            {
                Background = Brushes.White,
                BorderBrush = LineBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 8, 12, 8),
                VerticalAlignment = VerticalAlignment.Center
            };

            var newbiePanel = new StackPanel();
            var box = new CheckBox
            {
                Content = "新手模式",
                IsChecked = settings.NewbieTips,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextBrush,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            box.Checked += (s, e) => _setNewbie?.Invoke(true);
            box.Unchecked += (s, e) => _setNewbie?.Invoke(false);
            newbiePanel.Children.Add(box);
            newbiePanel.Children.Add(new TextBlock
            {
                Text = "关掉后不再弹操作提示",
                FontSize = 11,
                Foreground = MutedBrush,
                Margin = new Thickness(20, 2, 0, 0)
            });
            newbie.Child = newbiePanel;

            Grid.SetColumn(newbie, 2);
            grid.Children.Add(newbie);

            return grid;
        }

        // ---- 正文 ----

        private UIElement BuildBody(Settings settings)
        {
            var body = new StackPanel();

            body.Children.Add(BuildSteps(settings));

            var row = new Grid { Margin = new Thickness(0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var left = BuildHotkeyCard(settings);
            row.Children.Add(left);

            var right = BuildAfterSnipCard(settings);
            Grid.SetColumn(right, 2);
            row.Children.Add(right);

            body.Children.Add(row);
            body.Children.Add(BuildPasteCard(settings));
            body.Children.Add(BuildPinnedCard(settings));
            body.Children.Add(BuildAnnoCard());
            body.Children.Add(BuildOcrCard());
            return body;
        }

        private static UIElement BuildSteps(Settings settings)
        {
            var content = new StackPanel();
            content.Children.Add(SectionTitle("三步上手", "第一次用，照这三步走就行"));

            var steps = new Grid();
            string[] nos = { "1", "2", "3" };
            string[] titles = { "框选截图", "贴到屏幕上", "圈画或识字" };
            string[] descs =
            {
                "按 " + settings.Snip.Text + "，拖动鼠标框住要的部分；Esc 取消，只复制不贴屏时只进剪贴板。",
                "截图自动贴到屏幕上，四周蓝边闪一下就是贴好了；可拖动、滚轮缩放。",
                "右键选「批注」画框圈重点，或选「文字识别」把图上的字框选复制。"
            };

            for (var i = 0; i < 3; i++)
            {
                var column = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
                steps.ColumnDefinitions.Add(column);

                var cell = new Border
                {
                    Background = SoftBrush,
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(12, 10, 12, 12),
                    Margin = new Thickness(i == 0 ? 0 : 5, 0, i == 2 ? 0 : 5, 0)
                };

                var panel = new StackPanel();
                panel.Children.Add(new TextBlock
                {
                    Text = nos[i] + "　" + titles[i],
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = TextBrush
                });
                panel.Children.Add(new TextBlock
                {
                    Text = descs[i],
                    FontSize = 11.8,
                    Foreground = MutedBrush,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 18,
                    Margin = new Thickness(0, 5, 0, 0)
                });
                cell.Child = panel;

                Grid.SetColumn(cell, i);
                steps.Children.Add(cell);
            }

            content.Children.Add(steps);
            return Card(content);
        }

        private static UIElement BuildHotkeyCard(Settings settings)
        {
            var content = new StackPanel();
            content.Children.Add(SectionTitle("快捷键", "都能自己改：托盘右键 →「快捷键设置…」"));

            content.Children.Add(Table(
                new[] { 0.30, 0.20, 0.50 },
                new[] { "功能", "默认热键", "说明" },
                new[] { "截图并贴图", settings.Snip.Text, "框选后直接贴到屏幕上" },
                new[] { "贴剪贴板图片", settings.Paste.Text, "先把图贴出来，滚轮调透明度，中键落定" },
                new[] { "识别剪贴板文字", settings.Ocr.Text, "不用贴出图片，直接出识别结果" }));

            content.Children.Add(new TextBlock
            {
                Text = "被别的程序占用时会自动换一个可用的键，并在启动时提示。",
                FontSize = 11,
                Foreground = MutedBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0)
            });

            content.Children.Add(new TextBlock
            {
                Text = "同一窗口下半张卡片里还有：自动截图 / 自动点击截图的文件夹、间隔、张数、点击次数、点后等待，"
                       + "以及「图片批量生成 PDF…」——把这个文件夹里的图片按文件名顺序合成 all-年月日_时分秒.pdf，"
                       + "仍放在同一文件夹，不会覆盖旧的。",
                FontSize = 11,
                Foreground = MutedBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0)
            });

            return Card(content);
        }

        private static UIElement BuildAfterSnipCard(Settings settings)
        {
            var content = new StackPanel();
            content.Children.Add(SectionTitle("截图之后", "要不要自动贴屏，可以自己定"));

            content.Children.Add(Table(
                new[] { 0.46, 0.54 },
                new[] { "设置", "效果" },
                new[] { "直接贴到屏幕（默认）", "截完就贴在屏幕上，四周蓝边亮 1 秒提示位置" },
                new[] { "只复制到剪贴板", "截完不贴屏，直接切到别的软件 Ctrl+V 粘贴" },
                new[] { "在哪儿改", "托盘右键勾选「截图后直接贴到屏幕」，或设置窗口里勾选" }));

            content.Children.Add(new TextBlock
            {
                Text = "只复制模式下，想贴到屏幕上就按 " + settings.Paste.Text + "。",
                FontSize = 11,
                Foreground = MutedBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0)
            });

            return Card(content);
        }

        private static UIElement BuildPasteCard(Settings settings)
        {
            var content = new StackPanel();
            content.Children.Add(SectionTitle("贴图：先调透明度，再落定", "贴出来的图先停在「待确认」，调好了按中键"));

            content.Children.Add(Table(
                new[] { 0.30, 0.70 },
                new[] { "操作", "效果" },
                new[] { "贴出来（" + settings.Paste.Text + "）", "图片四周虚线框，下方一条确认条（在图片外面），先按 100% 显示" },
                new[] { "滚轮", "调这张图的不透明度：一格 5%，范围 10%~100%，确认条上「透明 N%」实时跟着变" },
                new[] { "右键", "快捷百分比 100% / 80% / 60% / 40% / 20%（当前值打勾），下面是确认贴图 / 取消" },
                new[] { "鼠标中键 /「确认贴图」", "定下来：按当前透明度贴到屏幕上，同时复制到剪贴板" },
                new[] { "Esc / 双击 /「取消」", "这张不贴，直接收掉，剪贴板不动" },
                new[] { "已经贴好的图", "右键 →「调整透明度（滚轮）」，回到同样的确认条（按钮是「完成」），调完中键 /「完成」/ Esc / 右键 收工" }));

            content.Children.Add(new TextBlock
            {
                Text = "透明度只影响屏幕上这一层显示：复制、另存、识别、批注用的都是原像素，不会把图真的调淡。"
                       + "截图（" + settings.Snip.Text + "）那条路不变，松手即贴屏，不进这一步。",
                FontSize = 11,
                Foreground = MutedBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0)
            });

            return Card(content);
        }

        private static UIElement BuildPinnedCard(Settings settings)
        {
            var content = new StackPanel();
            content.Children.Add(SectionTitle("贴在屏幕上的图，能做什么", "鼠标停上去才出右键菜单，平时不挡视线"));

            content.Children.Add(Table(
                new[] { 0.26, 0.74 },
                new[] { "操作", "效果" },
                new[] { "鼠标停上去", "出现 1px 蓝边和右键菜单入口" },
                new[] { "右键", "菜单：文字识别 / 批注 / 滚动截图 / 自动定时截图 / 自动点击截图 / 复制 / 另存为 / 放大缩小 / 调整透明度（滚轮） / 置顶 / 关于" },
                new[] { "滚动截图", "滚轮往下滚，右边预览越拼越长；确认贴图 / 保存 / 取消" },
                new[] { "自动定时截图", "以这张图的区域为准按间隔连拍 N 张，右上角小牌子可随时停" },
                new[] { "自动点击截图", "触发后鼠标停在要点的位置按一下滚轮选定点击点（可以在区域外）；先拍一张点击前的，再点一下 → 等刷新 → 拍一张，点 N 次共 N+1 张" },
                new[] { "左键拖动", "挪动这张贴图的位置" },
                new[] { "滚轮", "放大 / 缩小（Ctrl+滚轮在批注里缩放图片）" },
                new[] { "双击 / Esc", "关闭这张贴图，避免一直挡在屏幕上" }));

            content.Children.Add(new TextBlock
            {
                Text = "贴图是独立小窗口、始终置顶；关掉软件不会删除原图，只是关掉这层贴在屏幕上的图。",
                FontSize = 11,
                Foreground = MutedBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0)
            });

            return Card(content);
        }

        private static UIElement BuildAnnoCard()
        {
            var content = new StackPanel();
            content.Children.Add(SectionTitle("批注工具", "右键 →「批注」，工具条在图片外面，不遮内容"));

            var chips = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
            string[,] tools =
            {
                { "1", "框" }, { "2", "圆" }, { "3", "实框" }, { "4", "实圆" }, { "5", "箭" },
                { "6", "笔" }, { "7", "荧光" }, { "8", "马赛克" }, { "9", "文字" }, { "0", "橡皮" }, { "B", "背擦（擦成透明）" }
            };

            for (var i = 0; i < tools.GetLength(0); i++)
            {
                var chip = new Border
                {
                    Background = SoftBrush,
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(7, 3, 7, 3),
                    Margin = new Thickness(0, 0, 5, 5)
                };
                chip.Child = new TextBlock
                {
                    Text = tools[i, 0] + "　" + tools[i, 1],
                    FontSize = 11.8,
                    Foreground = TextBrush
                };
                chips.Children.Add(chip);
            }

            content.Children.Add(chips);

            content.Children.Add(Table(
                new[] { 0.30, 0.70 },
                new[] { "操作", "效果" },
                new[] { "滚轮", "调线宽 / 字号；马赛克调方块大小；背擦调笔头大小" },
                new[] { "背擦（B）", "抹过的地方变透明，擦掉背景就是异形贴图；透明处默认点得穿" },
                new[] { "颜色", "工具条上 12 个常用色，末尾彩虹块可调任意色" },
                new[] { "Ctrl+Z", "撤销上一笔（含背擦的那一笔），也可点工具条上的「撤销」" },
                new[] { "拖动图元", "画完还能拖动位置，改的是手指/鼠标指着的那一笔" },
                new[] { "Esc / 右键", "退出批注，批注会一起存进复制/另存的图片" }));

            content.Children.Add(new TextBlock
            {
                Text = "复制/另存会把擦出来的透明一起带走（PNG 保 alpha；JPG 不支持透明）。透明 PNG 直接贴进来也是透明的。",
                FontSize = 11,
                Foreground = MutedBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0)
            });

            return Card(content);
        }

        private static UIElement BuildOcrCard()
        {
            var content = new StackPanel();
            content.Children.Add(SectionTitle("文字识别（OCR）", "本地离线识别，不联网、不上传图片"));

            content.Children.Add(Table(
                new[] { 0.34, 0.66 },
                new[] { "操作", "效果" },
                new[] { "右键 → Windows 内核（快）", "用系统自带 OCR，轻量离线、响应快；识别结果直接标在原图位置" },
                new[] { "右键 → Paddle 内核（准）", "用外置 PaddleOCR V5，细笔画/低对比更准；首次加载模型较慢" },
                new[] { "单击 / 拖动", "单击选一个字；按住拖动在行内连续选字，也可跨行连续选，松开即复制" },
                new[] { "Ctrl+A / Ctrl+C", "全选全部文字 / 复制当前选中的文字" },
                new[] { "Esc / 右键", "退出识别模式，回到普通贴图" }));

            content.Children.Add(new TextBlock
            {
                Text = "两个内核按次选用：Windows 自带 OCR 装好系统语言包即可、断网可用；Paddle 是随包外置组件，缺组件时自动回退 Windows OCR。",
                FontSize = 11,
                Foreground = MutedBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0)
            });

            return Card(content);
        }

        // ---- 底部 ----

        private UIElement BuildFooter(Action openHotkeys, Action openAbout, IList<string> hotkeyNotes)
        {
            var grid = new Grid { Margin = new Thickness(20, 8, 20, 16) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            if (hotkeyNotes != null && hotkeyNotes.Count > 0)
            {
                left.Children.Add(new TextBlock
                {
                    Text = "注意：这些快捷键被别的程序占用，没生效 —— " + string.Join("；", hotkeyNotes),
                    FontSize = 11.5,
                    Foreground = WarnBrush,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 4)
                });
            }

            left.Children.Add(new TextBlock
            {
                Text = "作者 WJieson　·　WJieson@163.com　·　个人与公司内部免费使用，商用条款见「关于」里的许可协议",
                FontSize = 11,
                Foreground = MutedBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, hotkeyNotes != null && hotkeyNotes.Count > 0 ? 4 : 0, 0, 0)
            });
            grid.Children.Add(left);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            var hotkeyButton = new Button
            {
                Content = "快捷键与设置…",
                Style = (Style)Application.Current.Resources["PlainButton"],
                Margin = new Thickness(0, 0, 8, 0)
            };
            hotkeyButton.Click += (s, e) => openHotkeys?.Invoke();
            buttons.Children.Add(hotkeyButton);

            var aboutButton = new Button
            {
                Content = "关于…",
                Style = (Style)Application.Current.Resources["PlainButton"],
                Margin = new Thickness(0, 0, 8, 0)
            };
            aboutButton.Click += (s, e) => openAbout?.Invoke();
            buttons.Children.Add(aboutButton);

            var closeButton = new Button
            {
                Content = "关闭",
                Style = (Style)Application.Current.Resources["AccentButton"],
                IsCancel = true
            };
            closeButton.Click += (s, e) => Close();
            buttons.Children.Add(closeButton);

            Grid.SetColumn(buttons, 1);
            grid.Children.Add(buttons);

            return grid;
        }

        // ---- 排版本件 ----

        private static Border Card(UIElement content) => new Border
        {
            Background = Brushes.White,
            BorderBrush = LineBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 12, 14, 14),
            Margin = new Thickness(0, 0, 0, 12),
            Child = content
        };

        private static UIElement SectionTitle(string title, string hint)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };

            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(new Border
            {
                Width = 3,
                Height = 14,
                CornerRadius = new CornerRadius(2),
                Background = AccentBrush,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            head.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextBrush,
                VerticalAlignment = VerticalAlignment.Center
            });
            panel.Children.Add(head);

            if (!string.IsNullOrEmpty(hint))
            {
                panel.Children.Add(new TextBlock
                {
                    Text = hint,
                    FontSize = 11,
                    Foreground = MutedBrush,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(11, 3, 0, 0)
                });
            }

            return panel;
        }

        /// <summary>带表头的多列表格：第一列是灰一点的“键”，后面几列是说明。</summary>
        private static UIElement Table(double[] widths, string[] headers, params string[][] rows)
        {
            var grid = new Grid();

            for (var i = 0; i < widths.Length; i++)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(widths[i], GridUnitType.Star) });

            var rowIndex = 0;
            AddRow(grid, widths.Length, rowIndex++, headers, MutedBrush, true, true);
            foreach (var cells in rows)
                AddRow(grid, widths.Length, rowIndex++, cells, TextBrush, false, rowIndex <= rows.Length);

            return grid;
        }

        private static void AddRow(Grid grid, int columns, int rowIndex, string[] cells, Brush brush, bool isHeader, bool withLine)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            for (var column = 0; column < columns; column++)
            {
                var text = column < cells.Length ? cells[column] : string.Empty;
                var isKeyColumn = column == 0 && !isHeader;

                var block = new TextBlock
                {
                    Text = text,
                    FontSize = isHeader ? 11 : 12,
                    FontWeight = isHeader || isKeyColumn ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = isHeader || isKeyColumn ? MutedBrush : brush,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 18,
                    Margin = new Thickness(0, isHeader ? 0 : 6, 10, isHeader ? 5 : 6)
                };

                var host = new Border
                {
                    BorderBrush = new SolidColorBrush(Color.FromRgb(0xF0, 0xF3, 0xF8)),
                    BorderThickness = new Thickness(0, 0, 0, withLine ? 1 : 0),
                    Child = block
                };

                Grid.SetColumn(host, column);
                Grid.SetRow(host, rowIndex);
                grid.Children.Add(host);
            }
        }
    }
}




