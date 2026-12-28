using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Point = System.Windows.Point;

namespace PinOCR
{
    /// <summary>
    /// 贴图上的简单批注：矩形 / 椭圆 / 箭头 / 画笔 / 荧光笔 / 马赛克 / 文字 / 橡皮，
    /// 支持撤销、清空、复制、另存为。所有图元都用原图像素坐标保存，缩放窗口不会跑位；
    /// 复制/保存时把原图和标注合成一张图。
    /// </summary>
    public partial class PinnedWindow
    {
        /// <summary>常用色：深浅都有，白/黑在里面（白色专门用来盖字、挡背景）。</summary>
        private static readonly Color[] AnnoPalette =
        {
            Color.FromRgb(0xFF, 0x3B, 0x30), // 红
            Color.FromRgb(0xFF, 0x95, 0x00), // 橙
            Color.FromRgb(0xFF, 0xD6, 0x0A), // 黄
            Color.FromRgb(0x34, 0xC7, 0x59), // 绿
            Color.FromRgb(0x00, 0xC7, 0xBE), // 青
            Color.FromRgb(0x3B, 0x9E, 0xFF), // 蓝
            Color.FromRgb(0x5E, 0x5C, 0xE6), // 靛
            Color.FromRgb(0xAF, 0x52, 0xDE), // 紫
            Color.FromRgb(0xFF, 0x2D, 0x95), // 品红
            Color.FromRgb(0x1E, 0x25, 0x30), // 黑
            Color.FromRgb(0x8E, 0x99, 0xA8), // 灰
            Color.FromRgb(0xFF, 0xFF, 0xFF)  // 白
        };

        private static readonly string[] AnnoPaletteNames =
        {
            "红", "橙", "黄", "绿", "青", "蓝", "靛", "紫", "品红", "黑", "灰", "白"
        };

        private bool _annoMode;
        private AnnoTool _annoTool = AnnoTool.Rect;
        private Color _annoColor = AnnoPalette[0];
        private double _annoThickness = 3.0;
        private double _annoFontSize = 22.0;                       // 文字批注字号（原图像素）
        private int _mosaicBlock = 8;                              // 马赛克块大小（原图像素，滚轮可调）
        private AnnoLineStyle _annoLineStyle = AnnoLineStyle.Solid;
        private AnnoArrowStyle _annoArrowStyle = AnnoArrowStyle.Single;

        private readonly List<AnnoShape> _shapes = new List<AnnoShape>();
        private readonly DrawingGroup _committed = new DrawingGroup();
        private readonly DrawingGroup _frame = new DrawingGroup();
        private DrawingGroup _draft;
        private readonly DrawingGroup _live = new DrawingGroup();

        /// <summary>撤销栈：一次操作可能是"加了一个标注"，也可能是"背景擦了一笔"。</summary>
        private sealed class AnnoOp
        {
            public EraseOp Erase;
        }

        private readonly List<AnnoOp> _ops = new List<AnnoOp>();

        private bool _annoDrawing;
        private Point _annoStart;      // 原图像素
        private Point _annoLast;       // 拖动中的最后一个点（滚轮改线宽时用它重建预览）
        private readonly List<Point> _annoPoints = new List<Point>();

        private AnnoShape _editingShape;
        private bool _committingText;
        private HotKeyHost _annoCancelHotkey;
        private readonly Dictionary<AnnoTool, Button> _toolButtons = new Dictionary<AnnoTool, Button>();
        private readonly List<Border> _colorDots = new List<Border>();
        private readonly Dictionary<Border, Color> _colorDotColors = new Dictionary<Border, Color>();
        private Border _moreColorDot;
        private TextBlock _sizeLabel;
        private Button _lineStyleButton;
        private Button _arrowStyleButton;

        /// <summary>1 个 DIP 对应多少原图像素。优先用批注画布的真实尺寸，缩放/高 DPI 下都成立。</summary>
        private double PxPerDip
        {
            get
            {
                var reference = AnnoLayer != null && AnnoLayer.ActualWidth > 1 ? AnnoLayer.ActualWidth : Width;
                return _source.PixelWidth / Math.Max(1.0, reference);
            }
        }

        private Point ToPixels(Point dip) => new Point(dip.X * PxPerDip, dip.Y * PxPerDip);

        private void AnnoItem_Click(object sender, RoutedEventArgs e)
        {
            if (_annoMode)
            {
                ExitAnnoMode();
                return;
            }

            EnterAnnoMode();
        }

        private void EnterAnnoMode()
        {
            if (_textMode)
                ExitTextMode();

            _annoMode = true;
            HoverBorder.Opacity = 0;
            TextLayer.Visibility = Visibility.Collapsed;

            AnnoImage.SourceSize = new Size(_source.PixelWidth, _source.PixelHeight);
            AnnoImage.Drawing = _live;
            AnnoFrame.Visibility = Visibility.Visible;
            RebuildFrame();
            RebuildLive();

            AnnoImage.Visibility = Visibility.Visible;
            AnnoLayer.Visibility = Visibility.Visible;
            AnnoTextHost.Visibility = Visibility.Visible;
            AnnoToolbar.Visibility = Visibility.Visible;

            // 工具条在图片外面 —— 窗口要加高一行，所以重新摆一次布局
            ApplyLayout();
            Dispatcher.BeginInvoke(new Action(() => { if (_annoMode) { FitToolbarWidth(); ApplyLayout(); } }),
                System.Windows.Threading.DispatcherPriority.Loaded);

            BuildToolbar();
            RefreshToolSelection();
            ShowAnnoHint("批注中：左键拖动绘制 · 工具条换工具/颜色（末尾彩虹块=自定义色）· 滚轮调线宽/字号 · 「背擦」把背景擦成透明（B）· Ctrl+Z 撤销 · Esc / 右键 退出");

            Cursor = _annoTool == AnnoTool.Text ? Cursors.IBeam : Cursors.Cross;

            // 贴图窗口平时不抢焦点，键盘事件收不到；进批注时把它提到前台，
            // 再挂一个临时全局 Esc 兜底（批注期间 Esc 一定退出，不会卡在批注态）。
            try
            {
                var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                Native.SetForeground(hwnd);
                Activate();
                Focus();
                Keyboard.Focus(this);
            }
            catch
            {
            }

            try
            {
                _annoCancelHotkey?.Dispose();
                _annoCancelHotkey = new HotKeyHost();
                if (!_annoCancelHotkey.Register(0, System.Windows.Forms.Keys.Escape, "批注取消 Esc",
                        () =>
                        {
                            if (!CancelAnnoText())
                                ExitAnnoMode();
                        }))
                {
                    _annoCancelHotkey.Dispose();
                    _annoCancelHotkey = null;
                }
            }
            catch
            {
                _annoCancelHotkey = null;
            }

            Log.Write("anno mode on");
        }

        protected override void OnClosed(EventArgs e)
        {
            _annoCancelHotkey?.Dispose();
            _annoCancelHotkey = null;
            base.OnClosed(e);
        }

        private Visibility VisibleIfFits() => Visibility.Visible;

        /// <summary>给绘图组垫一个"整张图大小"的透明底框（单文件导出/缩略时用，保持坐标基准一致）。</summary>
        private void RebuildFrame()
        {
            _frame.Children.Clear();
            using (var dc = _frame.Open())
                dc.DrawRectangle(Brushes.Transparent, null,
                    new Rect(0, 0, _source.PixelWidth, _source.PixelHeight));
        }

        private void RebuildLive()
        {
            _live.Children.Clear();
            _live.Children.Add(_frame);
            _live.Children.Add(_committed);
            if (_draft != null)
                _live.Children.Add(_draft);

            // DrawingGroup 是原地改的，元素不会自己知道，得显式重画
            AnnoImage?.Refresh();
        }

        /// <summary>工具条宽度跟着图片走（它在图片外面那一行，不用再加额外留白）。</summary>
        private void FitToolbarWidth()
        {
            if (AnnoToolbarPanel == null)
                return;

            var reference = ImageHost != null && ImageHost.ActualWidth > 1 ? ImageHost.ActualWidth : Width;
            var available = reference - 10;
            AnnoToolbarPanel.Width = double.IsNaN(available) || available < 120 ? 120 : available;
        }

        private void ExitAnnoMode()
        {
            CommitAnnoText();

            _annoMode = false;
            _annoDrawing = false;
            _erasingStroke = false;
            _strokeOp = null;
            _draft = null;
            HideEraseRing();

            AnnoImage.Visibility = Visibility.Collapsed;
            AnnoFrame.Visibility = Visibility.Collapsed;
            AnnoLayer.Visibility = Visibility.Collapsed;
            AnnoTextHost.Visibility = Visibility.Collapsed;
            AnnoToolbar.Visibility = Visibility.Collapsed;
            TextHint.Visibility = Visibility.Collapsed;
            TextHint.BeginAnimation(UIElement.OpacityProperty, null);
            TextHint.Opacity = 1;

            AnnoImage.Drawing = null;
            Cursor = Cursors.Arrow;
            _annoCancelHotkey?.Dispose();
            _annoCancelHotkey = null;
            Log.Write("anno mode off: shapes=" + _shapes.Count);

            // 窗口收回到图片大小
            ApplyLayout();
        }

        private void ShowAnnoHint(string text)
        {
            // 新手模式关掉后，这类“教你怎么用”的提示不再显示（工具条本身已经说明有批注功能）
            if (!Tips.Enabled)
            {
                TextHint.Visibility = Visibility.Collapsed;
                return;
            }

            TextHintText.Text = text;
            TextHint.Visibility = Visibility.Visible;
            TextHint.BeginAnimation(UIElement.OpacityProperty, null);
            TextHint.Opacity = 1;

            // 批注提示停留 3 秒后淡出，免得挡住图片下沿（马赛克常画在那儿）
            var fade = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(500))
            {
                BeginTime = TimeSpan.FromSeconds(3),
                FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop
            };

            fade.Completed += (s, e) =>
            {
                if (!_annoMode)
                    return;

                TextHint.Visibility = Visibility.Collapsed;
                TextHint.Opacity = 1;
            };

            TextHint.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        // ---- 工具栏 ----

        private void BuildToolbar()
        {
            AnnoToolbarPanel.Children.Clear();
            _toolButtons.Clear();
            _colorDots.Clear();
            _colorDotColors.Clear();
            _moreColorDot = null;

            // 工具按钮直接放进 WrapPanel：工具变多了，窄图上按按钮自己换行，不会整组被裁掉
            AddToolButton(AnnoToolbarPanel, AnnoTool.Rect, "框", "空心矩形框（1）");
            AddToolButton(AnnoToolbarPanel, AnnoTool.Ellipse, "圆", "空心椭圆/圈重点（2）");
            AddToolButton(AnnoToolbarPanel, AnnoTool.RectFill, "实框", "实心填充矩形，用来盖住、打码、标重点（3）");
            AddToolButton(AnnoToolbarPanel, AnnoTool.EllipseFill, "实圆", "实心填充椭圆（4）");
            AddToolButton(AnnoToolbarPanel, AnnoTool.Arrow, "箭", "箭头（5）");
            AddToolButton(AnnoToolbarPanel, AnnoTool.Pen, "笔", "自由画线（6）");
            AddToolButton(AnnoToolbarPanel, AnnoTool.Highlight, "荧", "荧光笔，半透明粗线（7）");
            AddToolButton(AnnoToolbarPanel, AnnoTool.Mosaic, "马", "马赛克，拖出一块（8）");
            AddToolButton(AnnoToolbarPanel, AnnoTool.Text, "字", "文字批注，点一下就能打字（9）");
            AddToolButton(AnnoToolbarPanel, AnnoTool.Eraser, "擦", "橡皮：点一下删掉那一笔（0）");
            AddToolButton(AnnoToolbarPanel, AnnoTool.BgErase, "背擦", "背景擦：把抹过的地方擦成透明，擦出异形贴图（B）；滚轮调笔头大小，Ctrl+Z 可撤销");

            AnnoToolbarPanel.Children.Add(Separator());

            var colors = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            AnnoToolbarPanel.Children.Add(colors);

            for (var i = 0; i < AnnoPalette.Length; i++)
            {
                var color = AnnoPalette[i];
                var dot = new Border
                {
                    Width = 14,
                    Height = 14,
                    CornerRadius = new CornerRadius(7),
                    Background = new SolidColorBrush(color),
                    BorderThickness = new Thickness(2),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0x8E, 0x99, 0xA8)),
                    Margin = new Thickness(2.5, 0, 2.5, 0),
                    Cursor = Cursors.Hand,
                    ToolTip = "颜色：" + AnnoPaletteNames[i]
                };

                var captured = color;
                var capturedDot = dot;
                dot.MouseLeftButtonDown += (s, e) =>
                {
                    _annoColor = captured;
                    RefreshToolSelection();
                    e.Handled = true;
                };

                _colorDots.Add(dot);
                _colorDotColors[capturedDot] = captured;
                colors.Children.Add(dot);
            }

            // 「更多」：彩虹块，点开自定义色值/混色面板
            _moreColorDot = new Border
            {
                Width = 16,
                Height = 16,
                CornerRadius = new CornerRadius(4),
                Background = RainbowBrush(),
                BorderThickness = new Thickness(2),
                BorderBrush = Brushes.Transparent,
                Margin = new Thickness(4, 0, 3, 0),
                Cursor = Cursors.Hand,
                ToolTip = "更多颜色：自定义色值 #RRGGBB、RGB 混色、不透明度"
            };
            _moreColorDot.MouseLeftButtonDown += (s, e) =>
            {
                OpenColorPicker();
                e.Handled = true;
            };
            colors.Children.Add(_moreColorDot);

            AnnoToolbarPanel.Children.Add(Separator());

            // 线型下拉（实线/虚线/点线/点划线）
            _lineStyleButton = DropDownButton("线型：" + LineStyleLabel(_annoLineStyle), "点这里选线型（实线/虚线/点线/点划线）",
                () => new (string, Action, bool)[]
                {
                    ("实线", () => { _annoLineStyle = AnnoLineStyle.Solid; AfterStyleChanged(); }, _annoLineStyle == AnnoLineStyle.Solid),
                    ("虚线", () => { _annoLineStyle = AnnoLineStyle.Dash; AfterStyleChanged(); }, _annoLineStyle == AnnoLineStyle.Dash),
                    ("点线", () => { _annoLineStyle = AnnoLineStyle.Dot; AfterStyleChanged(); }, _annoLineStyle == AnnoLineStyle.Dot),
                    ("点划线", () => { _annoLineStyle = AnnoLineStyle.DashDot; AfterStyleChanged(); }, _annoLineStyle == AnnoLineStyle.DashDot)
                });
            AnnoToolbarPanel.Children.Add(_lineStyleButton);

            // 箭头样式下拉
            _arrowStyleButton = DropDownButton("箭头：" + ArrowStyleLabel(_annoArrowStyle), "点这里选箭头样式（单头/双头/无头/细长头）",
                () => new (string, Action, bool)[]
                {
                    ("单箭头", () => { _annoArrowStyle = AnnoArrowStyle.Single; AfterStyleChanged(); }, _annoArrowStyle == AnnoArrowStyle.Single),
                    ("双箭头", () => { _annoArrowStyle = AnnoArrowStyle.Double; AfterStyleChanged(); }, _annoArrowStyle == AnnoArrowStyle.Double),
                    ("无箭头（纯线）", () => { _annoArrowStyle = AnnoArrowStyle.None; AfterStyleChanged(); }, _annoArrowStyle == AnnoArrowStyle.None),
                    ("细长箭头", () => { _annoArrowStyle = AnnoArrowStyle.Thin; AfterStyleChanged(); }, _annoArrowStyle == AnnoArrowStyle.Thin)
                });
            AnnoToolbarPanel.Children.Add(_arrowStyleButton);

            // 线宽/字号：只做显示，靠滚轮调（Snipaste 的做法）
            _sizeLabel = new TextBlock
            {
                Text = SizeLabelText(),
                FontFamily = new FontFamily("Microsoft YaHei UI"),
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(0x5A, 0x63, 0x70)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 6, 0),
                ToolTip = "滚轮上调粗/调大，滚轮下调细/调小（Ctrl+滚轮 = 缩放图片）"
            };
            AnnoToolbarPanel.Children.Add(_sizeLabel);

            AnnoToolbarPanel.Children.Add(Separator());

            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            AnnoToolbarPanel.Children.Add(actions);

            actions.Children.Add(SmallButton("撤销", "撤销上一笔（Ctrl+Z）", null, UndoAnno));
            actions.Children.Add(SmallButton("清空", "清掉所有批注", null, ClearAnno));
            actions.Children.Add(SmallButton("复制", "复制带批注的图片", null, CopyComposite));
            actions.Children.Add(SmallButton("保存", "另存为 PNG/JPG", null, SaveComposite));

            var exit = SmallButton("退出批注", "退出批注（Esc / 右键）", null, ExitAnnoMode);
            exit.Foreground = new SolidColorBrush(Color.FromRgb(0xC0, 0x39, 0x2B));
            actions.Children.Add(exit);

            FitToolbarWidth();
        }

        private void AfterStyleChanged()
        {
            BuildToolbar();
            RefreshToolSelection();
        }

        /// <summary>「更多颜色」那个小方块的底：一圈彩虹，提示这里能调出任意颜色。</summary>
        private static Brush RainbowBrush()
        {
            var brush = new LinearGradientBrush();
            brush.StartPoint = new Point(0, 0);
            brush.EndPoint = new Point(1, 1);
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0xFF, 0x3B, 0x30), 0.0));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0xFF, 0xD6, 0x0A), 0.3));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x34, 0xC7, 0x59), 0.5));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x00, 0xC7, 0xBE), 0.68));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x3B, 0x9E, 0xFF), 0.84));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0xAF, 0x52, 0xDE), 1.0));
            brush.Freeze();
            return brush;
        }

        /// <summary>打开自定义颜色面板；选定了就用它当当前色，并刷新色块高亮。</summary>
        private void OpenColorPicker()
        {
            try
            {
                var picker = new ColorPickerWindow(_annoColor, this);
                if (picker.ShowDialog() == true)
                    _annoColor = picker.SelectedColor;
            }
            catch (Exception ex)
            {
                Log.Write("color picker failed: " + ex.Message);
            }

            RefreshToolSelection();
            Log.Write("anno color: " + _annoColor);
        }

        private static string LineStyleLabel(AnnoLineStyle style) => style switch
        {
            AnnoLineStyle.Dash => "虚线",
            AnnoLineStyle.Dot => "点线",
            AnnoLineStyle.DashDot => "点划线",
            _ => "实线"
        };

        private static string ArrowStyleLabel(AnnoArrowStyle style) => style switch
        {
            AnnoArrowStyle.Double => "双头",
            AnnoArrowStyle.None => "无头",
            AnnoArrowStyle.Thin => "细长",
            _ => "单头"
        };

        private string SizeLabelText()
        {
            if (_annoTool == AnnoTool.Text)
                return "字号 " + (int)Math.Round(_annoFontSize) + "（滚轮调）";

            if (_annoTool == AnnoTool.RectFill || _annoTool == AnnoTool.EllipseFill)
                return "实心填充（无粗细）";

            if (_annoTool == AnnoTool.Highlight)
                return "线宽 " + ThicknessFor(_annoTool).ToString("0.#") + "（滚轮调）";

            if (_annoTool == AnnoTool.Mosaic)
                return "块 " + _mosaicBlock + "（滚轮调）";

            if (_annoTool == AnnoTool.BgErase)
                return "笔头 " + (int)Math.Round(_eraseSize) + "（滚轮调）";

            return "线宽 " + _annoThickness.ToString("0.#") + "（滚轮调）";
        }

        /// <summary>带下拉菜单的按钮：点一下弹出选项，选项前带勾。</summary>
        private Button DropDownButton(string label, string tip, Func<(string Label, Action Apply, bool Checked)[]> items)
        {
            var button = SmallButton(label + " ▾", tip, null, null);
            button.Padding = new Thickness(8, 3, 8, 3);

            button.Click += (s, e) =>
            {
                var menu = new ContextMenu
                {
                    PlacementTarget = button,
                    Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                    FontFamily = new FontFamily("Microsoft YaHei UI"),
                    FontSize = 12.5
                };

                foreach (var (text, apply, isChecked) in items())
                {
                    var item = new MenuItem
                    {
                        Header = text,
                        IsCheckable = true,
                        IsChecked = isChecked,
                        FontWeight = isChecked ? FontWeights.SemiBold : FontWeights.Normal
                    };

                    var captured = apply;
                    item.Click += (s2, e2) => captured();
                    menu.Items.Add(item);
                }

                menu.IsOpen = true;
            };

            return button;
        }

        private string _annoThicknessLabel() => "线" + (int)_annoThickness;

        /// <summary>能靠滚轮改粗细的工具（文字改字号；马赛克改块大小；橡皮没有可调的）。</summary>
        private static bool IsThicknessTool(AnnoTool tool)
            => tool == AnnoTool.Rect || tool == AnnoTool.Ellipse || tool == AnnoTool.Arrow
               || tool == AnnoTool.Pen || tool == AnnoTool.Highlight || tool == AnnoTool.Mosaic;

        /// <summary>正在拖动时能改粗细的（马赛克拖动时预览的是虚线框，改了看不出来，所以不接）。</summary>
        private static bool IsDraftThicknessTool(AnnoTool tool)
            => IsThicknessTool(tool) && tool != AnnoTool.Mosaic;

        /// <summary>
        /// 批注态滚轮：**只在真有一个对象可调时才动**，其余情况（空白处、马赛克、橡皮、文字已落笔）什么都不做。
        /// 返回 true 表示这一下滚轮被批注吃掉了。
        /// </summary>
        private bool TryAdjustAnnoByWheel(int direction, Point pxAtCursor)
        {
            // 1) 文字输入框开着：滚轮 = 字号（实时）；一旦落笔，字号就不再随滚轮变
            if (_editingShape != null)
            {
                _annoFontSize = Math.Clamp(_annoFontSize + direction * 2, 10, 96);
                _editingShape.FontSize = _annoFontSize;
                AnnoTextBox.FontSize = Math.Max(8, _annoFontSize / Math.Max(0.0001, PxPerDip));
                RefreshSizeLabel();
                ShowAnnoHint("字号 " + (int)Math.Round(_annoFontSize) + " px（滚轮调，Ctrl+滚轮缩放图片）");
                Log.Write("anno wheel: font=" + _annoFontSize + " target=editing");
                return true;
            }

            if (!IsThicknessTool(_annoTool) && _annoTool != AnnoTool.BgErase)
                return false;      // 橡皮 / 「字」但没在输入 → 不响应

            // 背景擦：滚轮就是笔头大小（对象很明确 = 这个笔头，所以随时可调）
            if (_annoTool == AnnoTool.BgErase)
            {
                var next = Math.Clamp(_eraseSize + direction * Math.Max(2, _eraseSize * 0.15), 6, 320);
                if (Math.Abs(next - _eraseSize) < 0.5)
                    return false;

                _eraseSize = next;
                UpdateEraseRing(ToDip(pxAtCursor), true);
                ShowAnnoHint("背景擦笔头 " + (int)Math.Round(_eraseSize) + " px（滚轮调，擦过的地方是透明的）");
                Log.Write("anno wheel: eraseSize=" + _eraseSize);
                return true;
            }

            // 2) 正在拖的那一笔：改线宽，预览当场重画
            if (_annoDrawing)
            {
                if (!IsDraftThicknessTool(_annoTool))
                    return false;

                StepThickness(direction, _annoTool);
                RebuildDraftNow();
                RefreshSizeLabel();
                ShowAnnoHint("线宽 " + ThicknessFor(_annoTool).ToString("0.#") + " px（滚轮调，Ctrl+滚轮缩放图片）");
                Log.Write("anno wheel: thickness=" + ThicknessFor(_annoTool) + " target=draft");
                return true;
            }

            // 3) 已经画好的：改"最近的那一笔"（鼠标正好指着某一笔，就是那一笔）
            var index = FindThicknessTarget(pxAtCursor);
            if (index < 0)
                return false;      // 这个工具还没画过 → 不响应

            var shape = _shapes[index];
            if (!StepThicknessOf(shape, direction))
                return false;      // 已经到上限/下限，什么都没变

            _committed.Children[index] = AnnoRenderer.Build(shape);
            AnnoImage?.Refresh();
            RefreshSizeLabel();
            ShowAnnoHint(shape.Tool == AnnoTool.Mosaic
                ? "马赛克块 " + shape.MosaicBlock + " px（改的是第 " + (index + 1) + " 笔，Ctrl+滚轮缩放图片）"
                : "线宽 " + shape.Thickness.ToString("0.#") + " px（改的是第 " + (index + 1) + " 笔，Ctrl+滚轮缩放图片）");
            Log.Write(shape.Tool == AnnoTool.Mosaic
                ? "anno wheel: mosaicBlock=" + shape.MosaicBlock + " target=shape#" + (index + 1)
                : "anno wheel: thickness=" + shape.Thickness + " target=shape#" + (index + 1));
            return true;
        }

        /// <summary>把 _annoThickness 换算成某工具真正画出来的粗细（荧光笔按倍数放大）。</summary>
        private double ThicknessFor(AnnoTool tool)
            => tool == AnnoTool.Highlight ? Math.Max(14, _annoThickness * 4.5) : _annoThickness;

        private void StepThickness(int direction, AnnoTool tool)
        {
            var step = tool == AnnoTool.Highlight ? 0.5 : 1.0;
            _annoThickness = Math.Clamp(_annoThickness + direction * step, 1, 24);
        }

        /// <summary>改"已经画好的一笔"：从它自己的粗细上加/减（马赛克改块大小）。返回 false 表示没变。</summary>
        private bool StepThicknessOf(AnnoShape shape, int direction)
        {
            if (shape.Tool == AnnoTool.Mosaic)
            {
                var next = Math.Clamp(shape.MosaicBlock + direction * 2, 3, 60);
                if (next == shape.MosaicBlock)
                    return false;

                var mosaic = AnnoRenderer.Pixelate(_source, shape.Rect, next);
                if (mosaic == null)
                    return false;

                shape.MosaicBlock = next;
                shape.Mosaic = mosaic;
                _mosaicBlock = next;
                return true;
            }

            if (shape.Tool == AnnoTool.Highlight)
            {
                var next = Math.Clamp(shape.Thickness + direction * 2.25, 14, 108);
                if (Math.Abs(next - shape.Thickness) < 0.01)
                    return false;

                shape.Thickness = next;
                _annoThickness = shape.Thickness / 4.5;
                return true;
            }

            var thin = Math.Clamp(shape.Thickness + direction * 1.0, 1, 24);
            if (Math.Abs(thin - shape.Thickness) < 0.01)
                return false;

            shape.Thickness = thin;
            _annoThickness = shape.Thickness;
            return true;
        }

        private void RefreshSizeLabel()
        {
            if (_sizeLabel != null)
                _sizeLabel.Text = SizeLabelText();
        }

        /// <summary>找滚轮要改的那一笔：先找鼠标指着的那一笔，找不到就用最后画的那一笔；都没有返回 -1。</summary>
        private int FindThicknessTarget(Point px)
        {
            for (var i = _shapes.Count - 1; i >= 0; i--)
            {
                if (_shapes[i].Tool != _annoTool)
                    continue;

                if (_shapes[i].Bounds().Contains(px))
                    return i;
            }

            for (var i = _shapes.Count - 1; i >= 0; i--)
            {
                if (_shapes[i].Tool == _annoTool)
                    return i;
            }

            return -1;
        }

        /// <summary>拖动过程中改线宽后，用当前起点/当前点立刻重建预览。</summary>
        private void RebuildDraftNow()
        {
            if (!_annoDrawing)
                return;

            var rect = RectFrom(_annoStart, _annoLast);

            _draft = (_annoTool == AnnoTool.Pen || _annoTool == AnnoTool.Highlight)
                ? AnnoRenderer.BuildDraft(_annoTool, _annoColor, EffectiveThickness(), _annoPoints, rect, _annoLineStyle, _annoArrowStyle)
                : AnnoRenderer.BuildDraft(_annoTool, _annoColor, EffectiveThickness(), null, rect, _annoLineStyle, _annoArrowStyle, _annoStart, _annoLast);

            UpdateDraft();
        }

        /// <summary>数字键 1~9、0 直接切工具，跟常见截图工具的用法一致。</summary>
        private bool TrySelectToolByNumber(Key key)
        {
            var index = key switch
            {
                Key.D1 or Key.NumPad1 => 0,
                Key.D2 or Key.NumPad2 => 1,
                Key.D3 or Key.NumPad3 => 2,
                Key.D4 or Key.NumPad4 => 3,
                Key.D5 or Key.NumPad5 => 4,
                Key.D6 or Key.NumPad6 => 5,
                Key.D7 or Key.NumPad7 => 6,
                Key.D8 or Key.NumPad8 => 7,
                Key.D9 or Key.NumPad9 => 8,
                Key.D0 or Key.NumPad0 => 9,
                _ => -1
            };

            if (index < 0)
                return false;

            // 文字输入框还开着的时候，数字键应该打进去，不能拿来切工具
            if (_editingShape != null)
                return false;

            // B = 背景擦（数字键 1~0 已经被十个工具占满了）
            if (key == Key.B)
            {
                _annoTool = AnnoTool.BgErase;
                RefreshToolSelection();
                Cursor = Cursors.Cross;
                HideEraseRing();
                return true;
            }

            var order = new[]
            {
                AnnoTool.Rect, AnnoTool.Ellipse, AnnoTool.RectFill, AnnoTool.EllipseFill,
                AnnoTool.Arrow, AnnoTool.Pen, AnnoTool.Highlight, AnnoTool.Mosaic,
                AnnoTool.Text, AnnoTool.Eraser
            };

            if (index >= order.Length)
                return false;

            _annoTool = order[index];
            RefreshToolSelection();
            Cursor = _annoTool == AnnoTool.Text ? Cursors.IBeam : Cursors.Cross;
            HideEraseRing();
            return true;
        }

        private void AddToolButton(Panel host, AnnoTool tool, string label, string tip)
        {
            var button = SmallButton(label, tip, null, () =>
            {
                // 切工具时先把正在输入的那段文字落笔，文本框随之关掉（右键仍是"取消这一段"）
                CommitAnnoText();

                _annoTool = tool;
                RefreshToolSelection();
                Cursor = tool == AnnoTool.Text ? Cursors.IBeam : Cursors.Cross;
                if (tool != AnnoTool.BgErase)
                    HideEraseRing();
            });

            _toolButtons[tool] = button;
            host.Children.Add(button);
        }

        private static Border Separator()
        {
            return new Border
            {
                Width = 1,
                Background = new SolidColorBrush(Color.FromRgb(0xD2, 0xD6, 0xDC)),
                Margin = new Thickness(5, 2, 5, 2)
            };
        }

        private Button SmallButton(string label, string tip, object tag, Action click)
        {
            var button = new Button
            {
                Content = label,
                FontFamily = new FontFamily("Microsoft YaHei UI"),
                FontSize = 12.5,
                Padding = new Thickness(7, 3, 7, 3),
                Margin = new Thickness(1, 0, 1, 0),
                MinWidth = 26,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = new SolidColorBrush(Color.FromRgb(0x1E, 0x25, 0x30)),
                Cursor = Cursors.Hand,
                Focusable = false,
                ToolTip = tip,
                Tag = tag
            };

            button.Click += (s, e) => click?.Invoke();
            return button;
        }

        private void RefreshToolSelection()
        {
            foreach (var pair in _toolButtons)
            {
                var selected = pair.Key == _annoTool;
                pair.Value.Background = selected
                    ? new SolidColorBrush(Color.FromRgb(0xD7, 0xE8, 0xFF))
                    : Brushes.Transparent;
                pair.Value.Foreground = new SolidColorBrush(selected
                    ? Color.FromRgb(0x1B, 0x6F, 0xD0)
                    : Color.FromRgb(0x1E, 0x25, 0x30));
            }

            foreach (var pair in _colorDotColors)
            {
                var selected = pair.Value == _annoColor;
                pair.Key.BorderBrush = selected
                    ? Brushes.White
                    : new SolidColorBrush(Color.FromArgb(0x66, 0x8E, 0x99, 0xA8));
                pair.Key.Effect = selected
                    ? new System.Windows.Media.Effects.DropShadowEffect
                        { Color = Colors.Black, BlurRadius = 3, ShadowDepth = 0, Opacity = 0.55 }
                    : null;
            }

            // 当前色不在常用色里（自定义色）时，让「更多」那个方块直接显示它
            if (_moreColorDot != null)
            {
                var isCustom = Array.IndexOf(AnnoPalette, _annoColor) < 0;
                _moreColorDot.Background = isCustom
                    ? new SolidColorBrush(_annoColor)
                    : RainbowBrush();
                _moreColorDot.BorderBrush = isCustom ? Brushes.White : Brushes.Transparent;
                _moreColorDot.Effect = isCustom
                    ? new System.Windows.Media.Effects.DropShadowEffect
                        { Color = Colors.Black, BlurRadius = 3, ShadowDepth = 0, Opacity = 0.55 }
                    : null;
            }

            RefreshSizeLabel();
        }

        // ---- 画布交互 ----

        private void AnnoLayer_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!_annoMode)
                return;

            e.Handled = true;
            var px = ToPixels(e.GetPosition(AnnoLayer));

            if (_annoTool == AnnoTool.Text)
            {
                BeginAnnoText(px, e.GetPosition(AnnoLayer));
                return;
            }

            if (_annoTool == AnnoTool.Eraser)
            {
                EraseAt(px);
                return;
            }

            if (_annoTool == AnnoTool.BgErase)
            {
                BeginEraseStroke(px);
                AnnoLayer.CaptureMouse();
                return;
            }

            _annoDrawing = true;
            _annoStart = px;
            _annoLast = px;
            _annoPoints.Clear();
            _annoPoints.Add(px);
            _draft = null;
            AnnoLayer.CaptureMouse();
        }

        private void AnnoLayer_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_annoMode)
                return;

            // 背景擦：不管有没有按下，笔头光圈都跟着鼠标走
            if (_annoTool == AnnoTool.BgErase)
                UpdateEraseRing(e.GetPosition(AnnoLayer), true);

            if (!_annoDrawing && !_erasingStroke)
                return;

            var px = ToPixels(e.GetPosition(AnnoLayer));

            if (_erasingStroke)
            {
                ContinueEraseStroke(px);
                return;
            }

            var rect = RectFrom(_annoStart, px);
            _annoLast = px;

            if (_annoTool == AnnoTool.Pen || _annoTool == AnnoTool.Highlight)
            {
                if (_annoPoints.Count == 0 ||
                    Math.Abs(px.X - _annoPoints[_annoPoints.Count - 1].X) +
                    Math.Abs(px.Y - _annoPoints[_annoPoints.Count - 1].Y) >= 1.5)
                    _annoPoints.Add(px);

                _draft = AnnoRenderer.BuildDraft(_annoTool, _annoColor, EffectiveThickness(), _annoPoints, rect,
                    _annoLineStyle, _annoArrowStyle);
            }
            else
            {
                _draft = AnnoRenderer.BuildDraft(_annoTool, _annoColor, EffectiveThickness(), null, rect,
                    _annoLineStyle, _annoArrowStyle, _annoStart, px);
            }

            UpdateDraft();
        }

        private void AnnoLayer_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_annoMode)
                return;

            if (_erasingStroke)
            {
                e.Handled = true;
                EndEraseStroke();
                AnnoLayer.ReleaseMouseCapture();
                return;
            }

            if (!_annoDrawing)
                return;

            e.Handled = true;
            _annoDrawing = false;
            AnnoLayer.ReleaseMouseCapture();

            var px = ToPixels(e.GetPosition(AnnoLayer));
            var rect = RectFrom(_annoStart, px);

            if (_annoTool == AnnoTool.Pen || _annoTool == AnnoTool.Highlight)
            {
                if (_annoPoints.Count == 0)
                    return;

                AddShape(new AnnoShape
                {
                    Tool = _annoTool,
                    Color = _annoColor,
                    Thickness = EffectiveThickness(),
                    LineStyle = _annoLineStyle,
                    ArrowStyle = _annoArrowStyle,
                    Points = new List<Point>(_annoPoints)
                });
            }
            else
            {
                if (rect.Width < 4 && rect.Height < 4)
                {
                    ClearDraft();
                    return;
                }

                var shape = new AnnoShape
                {
                    Tool = _annoTool,
                    Color = _annoColor,
                    Thickness = EffectiveThickness(),
                    LineStyle = _annoLineStyle,
                    ArrowStyle = _annoArrowStyle,
                    Rect = rect,
                    Start = _annoStart,
                    End = px
                };

                if (_annoTool == AnnoTool.Mosaic)
                {
                    var block = Math.Clamp(_mosaicBlock, 3, 60);
                    shape.MosaicBlock = block;
                    shape.Mosaic = AnnoRenderer.Pixelate(_source, rect, block);
                    if (shape.Mosaic == null)
                    {
                        ClearDraft();
                        return;
                    }
                }

                AddShape(shape);
            }

            ClearDraft();
        }

        private double EffectiveThickness()
            => ThicknessFor(_annoTool);

        private void AddShape(AnnoShape shape)
        {
            _shapes.Add(shape);
            _committed.Children.Add(AnnoRenderer.Build(shape));
            _ops.Add(new AnnoOp());        // 空 = 这一笔是"加了个标注"，撤销就删它
            AnnoImage?.Refresh();
            Log.Write("anno add: " + shape.Tool + " total=" + _shapes.Count);
        }

        private void UpdateDraft()
        {
            RebuildLive();
        }

        private void ClearDraft()
        {
            _draft = null;
            RebuildLive();
        }

        private void UndoAnno()
        {
            CommitAnnoText();
            if (_ops.Count == 0)
                return;

            var last = _ops[_ops.Count - 1];
            _ops.RemoveAt(_ops.Count - 1);

            // 上一手是背景擦：把像素还原
            if (last.Erase != null)
            {
                _eraseOps.Remove(last.Erase);
                UndoErase(last.Erase);
                return;
            }

            if (_shapes.Count == 0)
                return;

            var shape = _shapes[_shapes.Count - 1];
            _shapes.RemoveAt(_shapes.Count - 1);
            if (_committed.Children.Count > 0)
                _committed.Children.RemoveAt(_committed.Children.Count - 1);

            AnnoImage?.Refresh();
            Log.Write("anno undo: " + shape.Tool + " left=" + _shapes.Count);
        }

        private void ClearAnno()
        {
            _shapes.Clear();
            _committed.Children.Clear();
            _ops.Clear();
            ClearDraft();
            Log.Write("anno clear");
        }

        private void EraseAt(Point px)
        {
            for (var i = _shapes.Count - 1; i >= 0; i--)
            {
                var bounds = _shapes[i].Bounds();
                if (!bounds.Contains(px))
                    continue;

                _shapes.RemoveAt(i);
                _committed.Children.RemoveAt(i);
                AnnoImage?.Refresh();
                Log.Write("anno erase: left=" + _shapes.Count);
                return;
            }
        }

        private static Rect RectFrom(Point a, Point b)
        {
            return new Rect(
                Math.Min(a.X, b.X),
                Math.Min(a.Y, b.Y),
                Math.Abs(a.X - b.X),
                Math.Abs(a.Y - b.Y));
        }

        // ---- 文字批注 ----

        private void BeginAnnoText(Point px, Point dipPoint)
        {
            // 之前那段文字先落地，再开新的 —— 这样"点一下、打字、再点一下"能连着写好几段
            CommitAnnoText();

            var scale = 1.0 / Math.Max(0.0001, PxPerDip);

            _editingShape = new AnnoShape
            {
                Tool = AnnoTool.Text,
                Color = _annoColor,
                FontSize = _annoFontSize,
                TextOrigin = px
            };

            // 输入框要按当前缩放显示，字号本身是原图像素，滚轮调的就是它
            AnnoTextBox.FontSize = Math.Max(10, _annoFontSize * scale);
            AnnoTextBox.Foreground = new SolidColorBrush(_annoColor);
            AnnoTextBox.Text = string.Empty;
            AnnoTextBox.Visibility = Visibility.Visible;

            Canvas.SetLeft(AnnoTextBox, Math.Max(0, dipPoint.X));
            Canvas.SetTop(AnnoTextBox, Math.Max(0, dipPoint.Y));
            AnnoTextBox.Width = double.NaN;

            // 贴图窗口平时不抢焦点，输入框必须显式抢一次，否则打不进字（第二段字最常见）
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_editingShape == null)
                    return;

                try
                {
                    var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                    Native.SetForeground(hwnd);
                }
                catch
                {
                }

                AnnoTextBox.Focus();
                Keyboard.Focus(AnnoTextBox);
                AnnoTextBox.CaretIndex = AnnoTextBox.Text.Length;
            }), System.Windows.Threading.DispatcherPriority.Input);

            Log.Write("anno text begin at " + px);
        }

        private void AnnoTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // 中文输入法正在组字时，回车是给输入法的，不能当成"确认"
            if (e.Key == Key.ImeProcessed)
                return;

            if (e.Key == Key.Escape)
            {
                CancelAnnoText();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
            {
                if (string.IsNullOrEmpty(AnnoTextBox.Text))
                    return;      // 空的时候回车不提交，继续输入

                CommitAnnoText();
                e.Handled = true;
            }
        }

        private void AnnoTextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (!_committingText)
                CommitAnnoText();
        }

        private void CommitAnnoText()
        {
            if (_editingShape == null)
                return;

            var text = AnnoTextBox.Text;
            _committingText = true;
            AnnoTextBox.Visibility = Visibility.Collapsed;

            var shape = _editingShape;
            _editingShape = null;
            _committingText = false;

            if (string.IsNullOrWhiteSpace(text))
                return;

            shape.Text = text.TrimEnd();
            AddShape(shape);
        }

        /// <summary>取消文字输入；返回 true 表示刚才确实在输入文字（用于 Esc 分层处理）。</summary>
        private bool CancelAnnoText()
        {
            if (_editingShape == null && AnnoTextBox.Visibility != Visibility.Visible)
                return false;

            _committingText = true;
            _editingShape = null;
            AnnoTextBox.Text = string.Empty;
            AnnoTextBox.Visibility = Visibility.Collapsed;
            _committingText = false;
            return true;
        }

        // ---- 合成 / 输出 ----

        private BitmapSource RenderComposite()
        {
            if (_shapes.Count == 0)
                return _source;

            var width = _source.PixelWidth;
            var height = _source.PixelHeight;

            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (var dc = visual.RenderOpen())
            {
                dc.DrawImage(_source, new Rect(0, 0, width, height));
                foreach (var shape in _shapes)
                    dc.DrawDrawing(AnnoRenderer.Build(shape));
            }

            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            RenderOptions.SetBitmapScalingMode(bitmap, BitmapScalingMode.HighQuality);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }

        private void CopyComposite()
        {
            CommitAnnoText();
            var image = RenderComposite();
            // 先放常规位图（兼容所有接收方），再补一个 PNG 流：Windows 11 画图、Chrome、Office、
            // 微信/钉钉这些程序读 PNG 就能保住「背擦」擦出来的透明，粘过去还是异形
            var ok = ClipboardHelper.SetImage(image, keepAlpha: true);
            ShowAnnoHint(ok
                ? "已复制带批注的图片（" + image.PixelWidth + "×" + image.PixelHeight + "，透明处已保留 PNG）"
                : "复制失败：剪贴板被其他程序占用，再点一次试试");
            Log.Write("anno copy: ok=" + ok + " shapes=" + _shapes.Count);
        }

        private void SaveComposite()
        {
            CommitAnnoText();
            var dialog = new SaveFileDialog
            {
                Title = "保存带批注的图片",
                Filter = "PNG 图片 (*.png)|*.png|JPEG 图片 (*.jpg)|*.jpg",
                FileName = "批注_" + DateTime.Now.ToString("yyyyMMdd_HHmmss")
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

                ShowAnnoHint(Path.GetExtension(dialog.FileName).ToLowerInvariant() == ".jpg"
                    ? "已保存：" + dialog.FileName + "（JPG 不支持透明，异形边缘会变成白底；想保透明存 PNG）"
                    : "已保存：" + dialog.FileName);
            }
            catch (Exception ex)
            {
                ShowAnnoHint("保存失败：" + ex.Message);
            }
        }
    }
}
