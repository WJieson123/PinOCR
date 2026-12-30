using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace PinOCR
{
    /// <summary>
    /// 批注用的"更多颜色"面板：十六进制输入 + RGB 滑杆 + 不透明度，可当调色板用。
    /// 纯代码构建，和关于窗口一个路子，省掉一份 XAML。
    /// </summary>
    internal sealed class ColorPickerWindow : Window
    {
        private static readonly Color[] Presets =
        {
            Color.FromRgb(0xFF, 0x3B, 0x30), Color.FromRgb(0xFF, 0x95, 0x00), Color.FromRgb(0xFF, 0xD6, 0x0A),
            Color.FromRgb(0x34, 0xC7, 0x59), Color.FromRgb(0x00, 0xC7, 0xBE), Color.FromRgb(0x3B, 0x9E, 0xFF),
            Color.FromRgb(0x5E, 0x5C, 0xE6), Color.FromRgb(0xAF, 0x52, 0xDE), Color.FromRgb(0xFF, 0x2D, 0x95),
            Color.FromRgb(0x1E, 0x25, 0x30), Color.FromRgb(0x8E, 0x99, 0xA8), Color.FromRgb(0xFF, 0xFF, 0xFF)
        };

        private readonly TextBox _hexBox;
        private readonly Border _preview;
        private readonly Slider _r;
        private readonly Slider _g;
        private readonly Slider _b;
        private readonly Slider _alpha;
        private readonly TextBlock _rValue;
        private readonly TextBlock _gValue;
        private readonly TextBlock _bValue;
        private readonly TextBlock _alphaValue;
        private bool _syncing;

        public Color SelectedColor { get; private set; }

        public ColorPickerWindow(Color initial, Window owner)
        {
            SelectedColor = initial;

            Title = "自定义颜色";
            Width = 336;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Topmost = true;
            Background = Brushes.White;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            if (owner != null)
                Owner = owner;

            var root = new StackPanel { Margin = new Thickness(16, 14, 16, 14) };

            root.Children.Add(new TextBlock
            {
                Text = "自定义颜色",
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x1E, 0x25, 0x30)),
                Margin = new Thickness(0, 0, 0, 10)
            });

            // 预览（棋盘格垫底，半透明时也看得出浓淡）
            var checker = new DrawingBrush
            {
                TileMode = TileMode.Tile,
                Viewport = new Rect(0, 0, 16, 16),
                ViewportUnits = BrushMappingMode.Absolute,
                Drawing = new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 16, 16)))
            };
            var checkerGroup = new DrawingGroup();
            checkerGroup.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
            checkerGroup.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0xE6, 0xE9, 0xED)), null,
                new RectangleGeometry(new Rect(0, 0, 8, 8))));
            checkerGroup.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0xE6, 0xE9, 0xED)), null,
                new RectangleGeometry(new Rect(8, 8, 8, 8))));
            checker.Drawing = checkerGroup;
            checker.Freeze();

            _preview = new Border
            {
                Height = 46,
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xD2, 0xD6, 0xDC)),
                Background = checker,
                Margin = new Thickness(0, 0, 0, 10),
                Child = new Border
                {
                    Background = new SolidColorBrush(initial),
                    CornerRadius = new CornerRadius(5),
                    Margin = new Thickness(1)
                }
            };

            root.Children.Add(_preview);

            // 十六进制
            var hexRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            hexRow.Children.Add(new TextBlock
            {
                Text = "色值",
                Width = 56,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12.5,
                Foreground = new SolidColorBrush(Color.FromRgb(0x5A, 0x63, 0x70))
            });
            _hexBox = new TextBox
            {
                Width = 116,
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                FontSize = 13,
                Padding = new Thickness(5, 3, 5, 3),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _hexBox.TextChanged += HexBox_TextChanged;
            hexRow.Children.Add(_hexBox);
            hexRow.Children.Add(new TextBlock
            {
                Text = "  #RRGGBB",
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 11.5,
                Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA3, 0xAF))
            });

            var pickerBtn = new Button
            {
                Content = "取色",
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(8, 0, 0, 0),
                FontSize = 12.5,
                ToolTip = "按下并拖动，在屏幕任意位置松开即取该处颜色（Esc / 右键取消）"
            };
            pickerBtn.Click += (s, e) => StartEyedropper();
            hexRow.Children.Add(pickerBtn);

            root.Children.Add(hexRow);

            _r = MakeSlider(out _rValue, root, "红 R", 0, 255);
            _g = MakeSlider(out _gValue, root, "绿 G", 0, 255);
            _b = MakeSlider(out _bValue, root, "蓝 B", 0, 255);
            _alpha = MakeSlider(out _alphaValue, root, "不透明度", 10, 100);

            _r.ValueChanged += (s, e) => SliderChanged();
            _g.ValueChanged += (s, e) => SliderChanged();
            _b.ValueChanged += (s, e) => SliderChanged();
            _alpha.ValueChanged += (s, e) => SliderChanged();

            // 常用色快选：6 列两行，整齐不折行
            var presets = new UniformGrid
            {
                Columns = 6,
                Margin = new Thickness(0, 6, 0, 10)
            };
            foreach (var color in Presets)
            {
                var dot = new Border
                {
                    Height = 22,
                    CornerRadius = new CornerRadius(4),
                    Margin = new Thickness(0, 0, 4, 4),
                    Background = new SolidColorBrush(color),
                    BorderThickness = new Thickness(1),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(0xD2, 0xD6, 0xDC)),
                    Cursor = Cursors.Hand,
                    ToolTip = ColorText(color)
                };

                var captured = color;
                dot.MouseLeftButtonDown += (s, e) =>
                {
                    SetRgb(captured, null);
                    e.Handled = true;
                };
                presets.Children.Add(dot);
            }

            root.Children.Add(presets);

            // 按钮
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            var cancel = new Button
            {
                Content = "取消",
                MinWidth = 68,
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(0, 0, 8, 0),
                FontSize = 12.5,
                IsCancel = true
            };
            cancel.Click += (s, e) => { DialogResult = false; };
            buttons.Children.Add(cancel);

            var ok = new Button
            {
                Content = "确定",
                MinWidth = 68,
                Padding = new Thickness(10, 5, 10, 5),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromRgb(0x3B, 0x9E, 0xFF)),
                BorderThickness = new Thickness(0),
                IsDefault = true
            };
            ok.Click += (s, e) =>
            {
                SelectedColor = CurrentColor();
                DialogResult = true;
            };
            buttons.Children.Add(ok);

            root.Children.Add(buttons);
            Content = root;

            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    DialogResult = false;
                    e.Handled = true;
                }
            };

            _syncing = true;
            _r.Value = initial.R;
            _g.Value = initial.G;
            _b.Value = initial.B;
            _alpha.Value = Math.Max(10, initial.A / 2.55);
            _syncing = false;
            UpdateOutputs();
        }

        private Slider MakeSlider(out TextBlock valueText, Panel host, string label, double min, double max)
        {
            // DockPanel 排版：左边标签、右边数值、中间滑杆，不用星号列，导到任何宽度都不会把数值挤出去
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4), LastChildFill = true };

            var labelText = new TextBlock
            {
                Text = label,
                Width = 56,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12.5,
                Foreground = new SolidColorBrush(Color.FromRgb(0x5A, 0x63, 0x70))
            };
            DockPanel.SetDock(labelText, Dock.Left);
            row.Children.Add(labelText);

            var value = new TextBlock
            {
                Width = 44,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Right,
                Foreground = new SolidColorBrush(Color.FromRgb(0x1E, 0x25, 0x30))
            };
            DockPanel.SetDock(value, Dock.Right);
            row.Children.Add(value);

            var slider = new Slider
            {
                Minimum = min,
                Maximum = max,
                TickFrequency = 1,
                IsSnapToTickEnabled = true,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            row.Children.Add(slider);

            host.Children.Add(row);
            valueText = value;
            return slider;
        }

        private void SliderChanged()
        {
            if (_syncing)
                return;

            UpdateOutputs();
        }

        /// <summary>滑杆动了：只刷新预览、色值文字。</summary>
        private void UpdateOutputs()
        {
            var color = CurrentColor();
            if (_preview.Child is Border inner)
                inner.Background = new SolidColorBrush(color);

            _rValue.Text = ((int)_r.Value).ToString(CultureInfo.InvariantCulture);
            _gValue.Text = ((int)_g.Value).ToString(CultureInfo.InvariantCulture);
            _bValue.Text = ((int)_b.Value).ToString(CultureInfo.InvariantCulture);
            _alphaValue.Text = ((int)_alpha.Value) + "%";

            _syncing = true;
            _hexBox.Text = ColorText(color);
            _syncing = false;
        }

        private void SetRgb(Color color, byte? alphaPercent)
        {
            _syncing = true;
            _r.Value = color.R;
            _g.Value = color.G;
            _b.Value = color.B;
            if (alphaPercent.HasValue)
                _alpha.Value = Math.Max(10.0, alphaPercent.Value);
            _syncing = false;
            UpdateOutputs();
        }

        private void HexBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_syncing)
                return;

            var text = (_hexBox.Text ?? string.Empty).Trim().TrimStart('#');
            if (text.Length == 8)
            {
                if (!TryParseHex(text.Substring(0, 2), out var a))
                    return;
                if (!TryParseHex(text.Substring(2, 6), out var ar, out var ag, out var ab))
                    return;
                _syncing = true;
                _alpha.Value = Math.Max(10.0, Math.Min(100.0, a / 2.55));
                _r.Value = ar;
                _g.Value = ag;
                _b.Value = ab;
                _syncing = false;
                UpdateOutputs();
                return;
            }

            if (text.Length != 6)
                return;

            if (!TryParseHex(text, out var r, out var g, out var b))
                return;

            _syncing = true;
            _r.Value = r;
            _g.Value = g;
            _b.Value = b;
            _syncing = false;
            UpdateOutputs();
        }

        private static bool TryParseHex(string text, out int r, out int g, out int b)
        {
            r = g = b = 0;
            if (!TryParseHex(text.Substring(0, 2), out r))
                return false;
            if (!TryParseHex(text.Substring(2, 2), out g))
                return false;
            if (!TryParseHex(text.Substring(4, 2), out b))
                return false;
            return true;
        }

        private static bool TryParseHex(string text, out int value)
            => int.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);

        /// <summary>进入屏幕取色：按下拖动，松开时取松开位置的屏幕像素颜色；Esc / 右键取消。</summary>
        private void StartEyedropper()
        {
            var vs = System.Windows.Forms.SystemInformation.VirtualScreen;

            var overlay = new Window
            {
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
                ShowInTaskbar = false,
                Topmost = true,
                ResizeMode = ResizeMode.NoResize,
                Cursor = Cursors.Cross,
                Left = vs.Left,
                Top = vs.Top,
                Width = vs.Width,
                Height = vs.Height
            };
            if (Owner != null)
                overlay.Owner = Owner;

            // 蒙层几何直接用物理像素铺满整个虚拟屏幕，避免多屏 / 缩放把边缘留空
            overlay.SourceInitialized += (s, e) =>
            {
                var hwnd = new WindowInteropHelper(overlay).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    Native.SetWindowPos(hwnd, IntPtr.Zero, vs.Left, vs.Top, vs.Width, vs.Height,
                        Native.SWP_NOZORDER | Native.SWP_SHOWWINDOW);
                }
            };

            var picking = false;

            overlay.PreviewMouseLeftButtonDown += (s, e) =>
            {
                picking = true;
                overlay.CaptureMouse();
                e.Handled = true;
            };

            overlay.PreviewMouseLeftButtonUp += (s, e) =>
            {
                if (!picking)
                    return;
                picking = false;
                var cur = Native.GetCursorPosition();
                var color = SampleScreenColor(cur.X, cur.Y);
                overlay.Close();
                // 只取 RGB，保留面板当前的不透明度
                SetRgb(color, null);
                e.Handled = true;
            };

            overlay.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    overlay.Close();
                    e.Handled = true;
                }
            };

            overlay.PreviewMouseRightButtonUp += (s, e) =>
            {
                overlay.Close();
                e.Handled = true;
            };

            overlay.ShowDialog();
        }

        /// <summary>读取物理屏幕坐标处 1×1 像素的颜色（只取 RGB）。</summary>
        private static Color SampleScreenColor(int x, int y)
        {
            try
            {
                using (var bitmap = new System.Drawing.Bitmap(1, 1, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                using (var g = System.Drawing.Graphics.FromImage(bitmap))
                {
                    g.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(1, 1), System.Drawing.CopyPixelOperation.SourceCopy);
                    var px = bitmap.GetPixel(0, 0);
                    return Color.FromRgb(px.R, px.G, px.B);
                }
            }
            catch
            {
                return Colors.Black;
            }
        }

        private Color CurrentColor()
        {
            var alpha = (byte)Math.Round(Math.Clamp(_alpha.Value, 10, 100) * 2.55);
            return Color.FromArgb(alpha, (byte)_r.Value, (byte)_g.Value, (byte)_b.Value);
        }

        private static string ColorText(Color color)
            => "#" + color.R.ToString("X2") + color.G.ToString("X2") + color.B.ToString("X2");
    }
}
