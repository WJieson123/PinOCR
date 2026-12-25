using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PinOCR
{
    /// <summary>快捷键设置窗口：按一下组合键就录进去，保存时试着注册，被占用就提示换一个。</summary>
    public partial class HotkeyWindow : Window
    {
        private static readonly Brush NormalBorder = new SolidColorBrush(Color.FromRgb(0xD5, 0xDB, 0xE3));
        private static readonly Brush ActiveBorder = new SolidColorBrush(Color.FromRgb(0x3B, 0x9E, 0xFF));

        private readonly Settings _current;
        private readonly Func<Settings, string> _apply;

        internal HotkeyWindow(Settings current, Func<Settings, string> apply)
        {
            InitializeComponent();

            _current = current.Clone();
            _apply = apply;

            SnipBox.Text = _current.Snip.Text;
            PasteBox.Text = _current.Paste.Text;
            OcrBox.Text = _current.Ocr.Text;
            AutoPinBox.IsChecked = _current.AutoPinAfterSnip;
            NewbieBox.IsChecked = _current.NewbieTips;

            Loaded += (s, e) => SnipBox.Focus();
        }

        private void Box_GotFocus(object sender, RoutedEventArgs e) => Highlight(sender as TextBox);

        private void Highlight(TextBox box)
        {
            foreach (var candidate in new[] { SnipBox, PasteBox, OcrBox })
                candidate.BorderBrush = ReferenceEquals(candidate, box) ? ActiveBorder : NormalBorder;
        }

        private void Box_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            var box = sender as TextBox;
            if (box == null)
                return;

            // Tab 留给焦点切换，Esc 取消
            if (e.Key == Key.Tab)
                return;

            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
                return;
            }

            if (!HotkeySpec.TryFromKeyEvent(e.Key, Keyboard.Modifiers, out var spec))
            {
                StatusText.Text = "这个键不能单独当热键：字母/数字/符号要配 Ctrl、Alt、Shift 或 Win，功能键（F1~F12）可以单独用。";
                e.Handled = true;
                return;
            }

            box.Text = spec.Text;
            StatusText.Text = string.Empty;
            e.Handled = true;
        }

        private Settings Collect()
        {
            var result = new Settings();

            if (HotkeySpec.TryParse(SnipBox.Text, out var snip)) result.Snip = snip;
            if (HotkeySpec.TryParse(PasteBox.Text, out var paste)) result.Paste = paste;
            if (HotkeySpec.TryParse(OcrBox.Text, out var ocr)) result.Ocr = ocr;

            result.AutoPinAfterSnip = AutoPinBox.IsChecked == true;
            result.NewbieTips = NewbieBox.IsChecked == true;

            return result;
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            var settings = Collect();

            if (settings.Snip.Text == settings.Paste.Text || settings.Snip.Text == settings.Ocr.Text ||
                settings.Paste.Text == settings.Ocr.Text)
            {
                StatusText.Text = "三个热键不能重复，请改一个。";
                return;
            }

            var error = _apply(settings);
            if (!string.IsNullOrEmpty(error))
            {
                StatusText.Text = error;
                return;
            }

            DialogResult = true;
            Close();
        }

        private void Default_Click(object sender, RoutedEventArgs e)
        {
            var defaults = new Settings();
            SnipBox.Text = defaults.Snip.Text;
            PasteBox.Text = defaults.Paste.Text;
            OcrBox.Text = defaults.Ocr.Text;
            AutoPinBox.IsChecked = defaults.AutoPinAfterSnip;
            NewbieBox.IsChecked = defaults.NewbieTips;
            StatusText.Text = "已填回默认组合，点「保存并生效」才会真正切换。";
        }

        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
    }
}
