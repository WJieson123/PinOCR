using System;
using System.IO;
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
            AutoStartBox.IsChecked = _current.AutoStart;
            SelectTag(EngineBox, _current.OcrEngine);
            PaddleFolderBox.Text = _current.PaddleFolder ?? string.Empty;

            FolderBox.Text = _current.AutoShotFolder ?? string.Empty;
            IntervalBox.Text = Math.Max(1, _current.AutoShotIntervalSeconds).ToString();
            CountBox.Text = Math.Max(1, _current.AutoShotCount).ToString();
            ClickCountBox.Text = Math.Max(1, _current.AutoClickCount).ToString();
            ClickSettleBox.Text = Math.Max(100, _current.AutoClickSettleMs).ToString();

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
            result.AutoStart = AutoStartBox.IsChecked == true;
            result.OcrEngine = SelectedTag(EngineBox);
            result.PaddleFolder = (PaddleFolderBox.Text ?? string.Empty).Trim();

            result.AutoShotFolder = (FolderBox.Text ?? string.Empty).Trim();
            result.AutoShotIntervalSeconds = Math.Max(1, Math.Min(3600, ParseInt(IntervalBox.Text, 1)));
            result.AutoShotCount = Math.Max(1, Math.Min(999, ParseInt(CountBox.Text, 10)));
            result.AutoClickCount = Math.Max(1, Math.Min(999, ParseInt(ClickCountBox.Text, 10)));
            result.AutoClickSettleMs = Math.Max(100, Math.Min(10000, ParseInt(ClickSettleBox.Text, 700)));

            return result;
        }

        private static int ParseInt(string text, int fallback)
            => int.TryParse((text ?? string.Empty).Trim(), out var value) ? value : fallback;

        private static void SelectTag(ComboBox box, string tag)
        {
            foreach (var item in box.Items)
            {
                if (item is ComboBoxItem ci && (string)ci.Tag == tag)
                {
                    box.SelectedItem = ci;
                    return;
                }
            }
            box.SelectedIndex = 0;
        }

        private static string SelectedTag(ComboBox box)
            => box.SelectedItem is ComboBoxItem { Tag: string t } ? t : "windows";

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
            AutoStartBox.IsChecked = defaults.AutoStart;
            SelectTag(EngineBox, defaults.OcrEngine);
            PaddleFolderBox.Text = string.Empty;
            FolderBox.Text = string.Empty;
            IntervalBox.Text = defaults.AutoShotIntervalSeconds.ToString();
            CountBox.Text = defaults.AutoShotCount.ToString();
            ClickCountBox.Text = defaults.AutoClickCount.ToString();
            ClickSettleBox.Text = defaults.AutoClickSettleMs.ToString();
            StatusText.Text = "已填回默认组合，点「保存并生效」才会真正切换。";
        }

        private void Folder_Click(object sender, RoutedEventArgs e)
        {
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog())
            {
                dialog.Description = "选择自动截图的保存文件夹（留空则存到软件所在文件夹）";
                dialog.UseDescriptionForTitle = true;
                if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    FolderBox.Text = dialog.SelectedPath;
            }
        }

        private void PaddleDownload_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = AboutInfo.PaddlePluginUrl,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                StatusText.Text = "打开下载地址失败：" + ex.Message;
            }
        }

        private void PaddleFolder_Click(object sender, RoutedEventArgs e)
        {
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog())
            {
                dialog.Description = "选择外置 PaddleOCR 文件夹（含 PaddlePlugin.dll 的那一层）";
                dialog.UseDescriptionForTitle = true;
                if (!string.IsNullOrWhiteSpace(PaddleFolderBox.Text) && Directory.Exists(PaddleFolderBox.Text))
                    dialog.SelectedPath = PaddleFolderBox.Text;
                if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    PaddleFolderBox.Text = dialog.SelectedPath;
            }
        }

        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

        /// <summary>
        /// 图片批量生成 PDF：用上面那个「保存到」文件夹（= 自动截图/自动点击截图的目录），
        /// 把里面的图片按文件名顺序合成 all-年月日_时分秒.pdf，仍放同一文件夹。
        /// </summary>
        private async void Pdf_Click(object sender, RoutedEventArgs e)
        {
            var folder = (FolderBox.Text ?? string.Empty).Trim();
            if (folder.Length == 0)
                folder = Path.GetDirectoryName(Environment.ProcessPath) ?? string.Empty;

            PdfButton.IsEnabled = false;
            PdfHint.Text = "正在合成 PDF…";
            StatusText.Text = string.Empty;

            try
            {
                var dir = folder;
                var result = await System.Threading.Tasks.Task.Run(() => ImagePdf.Build(dir));

                PdfHint.Text = "已生成 " + result.Path + "（" + result.Pages + " 页，"
                               + (result.Bytes / 1024.0 / 1024.0).ToString("0.##") + " MB）";
                Toast.Show("图片已合成 PDF：" + result.Pages + " 页\n" + result.Path);
            }
            catch (Exception ex)
            {
                PdfHint.Text = "生成失败：" + ex.Message;
                Toast.Show("生成 PDF 失败：" + ex.Message);
            }
            finally
            {
                PdfButton.IsEnabled = true;
            }
        }
    }
}




