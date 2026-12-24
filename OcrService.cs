using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace PinOCR
{
    /// <summary>一行文字在**原图**里的位置（像素坐标），用来把识别结果盖回图片对应位置。</summary>
    internal sealed class OcrLineBox
    {
        public string Text { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double W { get; set; }
        public double H { get; set; }
    }

    internal sealed class OcrOutcome
    {
        public string Text { get; set; }
        public int LineCount { get; set; }
        public long ElapsedMs { get; set; }
        public string EngineTag { get; set; }
        public double Scale { get; set; }
        public string Failure { get; set; }

        /// <summary>被识别的原图（结果窗口直接显示它并叠加文字）。</summary>
        public BitmapSource Image { get; set; }

        /// <summary>逐行的位置信息，顺序即阅读顺序。</summary>
        public List<OcrLineBox> Lines { get; set; }
    }

    /// <summary>
    /// 基于 Windows 自带 OCR（Windows.Media.Ocr）的离线识别，不需要联网、不需要下载模型。
    /// </summary>
    internal static class OcrService
    {
        private static readonly object Sync = new object();
        private static OcrEngine _engine;
        private static string _engineTag;
        private static string _engineError;

        // 中文字符之间被 OCR 插入的空格，去掉更容易复制使用
        private static readonly Regex CjkSpace = new Regex(
            @"(?<=[\u3400-\u4dbf\u4e00-\u9fff\uf900-\ufaff])[ \t\u00A0]+(?=[\u3400-\u4dbf\u4e00-\u9fff\uf900-\ufaff])",
            RegexOptions.Compiled);

        // 数字之间的空格：1 52 → 152
        private static readonly Regex DigitSpace = new Regex(@"(?<=\d)[ \t\u00A0]+(?=\d)", RegexOptions.Compiled);

        // 小数点两侧的空格：8 . 6 → 8.6
        private static readonly Regex DotSpace = new Regex(@"(?<=\d)[ \t\u00A0]*\.[ \t\u00A0]*(?=\d)", RegexOptions.Compiled);

        // 标点前的多余空格
        private static readonly Regex SpaceBeforePunct = new Regex(
            @"[ \t\u00A0]+(?=[,.;:%!?)\]，。、；：！？）】》”’])", RegexOptions.Compiled);

        // 编号里被识成汉字「一」或长横的连接符
        private static readonly Regex DashLike = new Regex(
            @"(?<=[\dA-Za-z])[ \t\u00A0]*[—–－一][ \t\u00A0]*(?=[\dA-Za-z])", RegexOptions.Compiled);

        // 0.3 被识成 O.3
        private static readonly Regex LetterO = new Regex(@"(?<![A-Za-z])[Oo](?=\.\d)", RegexOptions.Compiled);

        // 单个字母被拆开：M 2 → M2、D VT2 → DVT2
        private static readonly Regex SplitLetter = new Regex(
            @"(?<=^|[^A-Za-z])([A-Za-z])[ \t\u00A0]+(?=[A-Za-z0-9]*\d)", RegexOptions.Compiled);

        // ± 5 % → ±5%
        private static readonly Regex PercentSpace = new Regex(@"(?<=[±])[ \t\u00A0]*(?=\d)|(?<=\d)[ \t\u00A0]*(?=%)", RegexOptions.Compiled);

        private static readonly Regex MultiSpace = new Regex(@"[ \t\u00A0]{2,}", RegexOptions.Compiled);

        // 比较符被拆开：> = 45N → >= 45N
        private static readonly Regex CompareSpace = new Regex(@"(?<=[<>])[ \t\u00A0]+(?==)|(?<==)[ \t\u00A0]+(?=[<>])",
            RegexOptions.Compiled);

        // 螺纹/尺寸里的乘号被读成 x 或 × 并带空格：M2 × 6 → M2×6
        private static readonly Regex TimesSpace = new Regex(
            @"(?<=[\dA-Za-z\u4e00-\u9fff])[ \t\u00A0]*[×xX][ \t\u00A0]*(?=\d)", RegexOptions.Compiled);

        // 行首编号被读成中文逗号：1， 螺丝 → 1. 螺丝
        private static readonly Regex LineStartNumber = new Regex(@"^(\d{1,2})[，,][ \t\u00A0]*", RegexOptions.Compiled | RegexOptions.Multiline);

        public static bool IsAvailable
        {
            get
            {
                EnsureEngine();
                return _engine != null;
            }
        }

        public static string EngineTag
        {
            get
            {
                EnsureEngine();
                return _engineTag;
            }
        }

        public static string EngineError
        {
            get
            {
                EnsureEngine();
                return _engineError;
            }
        }

        private static void EnsureEngine()
        {
            if (_engine != null || _engineError != null)
                return;

            lock (Sync)
            {
                if (_engine != null || _engineError != null)
                    return;

                foreach (var tag in new[] { "zh-Hans-CN", "zh-Hans", "zh-CN", "en-US" })
                {
                    try
                    {
                        var engine = OcrEngine.TryCreateFromLanguage(new Language(tag));
                        if (engine != null)
                        {
                            _engine = engine;
                            _engineTag = tag;
                            return;
                        }
                    }
                    catch
                    {
                        // 语言包缺失等情况，继续尝试下一个
                    }
                }

                try
                {
                    var fallback = OcrEngine.TryCreateFromUserProfileLanguages();
                    if (fallback != null)
                    {
                        _engine = fallback;
                        _engineTag = fallback.RecognizerLanguage?.LanguageTag ?? "user-profile";
                        return;
                    }
                }
                catch
                {
                }

                _engineError = "系统里没有可用的 OCR 语言包。请在 设置 → 时间和语言 → 语言 → 中文(简体) 的“可选功能”里安装“光学字符识别”。";
            }
        }

        public static async Task<OcrOutcome> RecognizeAsync(BitmapSource source)
        {
            EnsureEngine();

            var outcome = new OcrOutcome { EngineTag = _engineTag ?? "无", Image = source, Lines = new List<OcrLineBox>() };

            if (_engine == null)
            {
                outcome.Failure = _engineError ?? "OCR 引擎不可用。";
                return outcome;
            }

            var watch = Stopwatch.StartNew();

            try
            {
                var prepared = Preprocess(source, out var scale);
                outcome.Scale = scale;

                var png = EncodePng(prepared);

                using (var stream = new InMemoryRandomAccessStream())
                {
                    using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
                    {
                        writer.WriteBytes(png);
                        await writer.StoreAsync();
                        await writer.FlushAsync();
                        writer.DetachStream();
                    }

                    stream.Seek(0);
                    var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
                    using (var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied))
                    {
                        var result = await _engine.RecognizeAsync(bitmap);

                        var builder = new StringBuilder();
                        var lines = new List<string>();

                        foreach (var line in result.Lines)
                        {
                            var text = line.Text;
                            if (string.IsNullOrWhiteSpace(text))
                                continue;

                            lines.Add(text);

                            // 一行里所有单词的外框并起来 = 这行在原图上的位置
                            double minX = double.MaxValue, minY = double.MaxValue, maxX = 0, maxY = 0;
                            if (line.Words != null)
                            {
                                foreach (var word in line.Words)
                                {
                                    var box = word.BoundingRect;
                                    if (box.Width <= 0 && box.Height <= 0)
                                        continue;

                                    minX = Math.Min(minX, box.X);
                                    minY = Math.Min(minY, box.Y);
                                    maxX = Math.Max(maxX, box.X + box.Width);
                                    maxY = Math.Max(maxY, box.Y + box.Height);
                                }
                            }

                            if (minX != double.MaxValue)
                            {
                                outcome.Lines.Add(new OcrLineBox
                                {
                                    Text = Tidy(text),
                                    X = minX / scale,
                                    Y = minY / scale,
                                    W = (maxX - minX) / scale,
                                    H = (maxY - minY) / scale
                                });
                            }
                        }

                        foreach (var line in lines)
                            builder.AppendLine(line.Trim());

                        outcome.Text = Tidy(builder.ToString());
                        outcome.LineCount = lines.Count;
                    }
                }
            }
            catch (Exception ex)
            {
                outcome.Failure = ex.GetType().Name + "：" + ex.Message;
            }

            watch.Stop();
            outcome.ElapsedMs = watch.ElapsedMilliseconds;
            return outcome;
        }

        private static string Tidy(string text)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;

            text = text.Replace("\r\n", "\n");

            // 先把全角符号/全角数字统一成半角，后面的去空格规则才对得上
            text = text.Replace('．', '.').Replace('％', '%').Replace('＋', '+').Replace('－', '-')
                       .Replace('／', '/').Replace('＝', '=').Replace('＞', '>').Replace('＜', '<')
                       .Replace('０', '0').Replace('１', '1').Replace('２', '2').Replace('３', '3')
                       .Replace('４', '4').Replace('５', '5').Replace('６', '6').Replace('７', '7')
                       .Replace('８', '8').Replace('９', '9')
                       .Replace('Ａ', 'A').Replace('Ｂ', 'B').Replace('Ｃ', 'C').Replace('Ｄ', 'D')
                       .Replace('Ｅ', 'E').Replace('Ｆ', 'F').Replace('Ｇ', 'G').Replace('Ｈ', 'H')
                       .Replace('Ｉ', 'I').Replace('Ｊ', 'J').Replace('Ｋ', 'K').Replace('Ｌ', 'L')
                       .Replace('Ｍ', 'M').Replace('Ｎ', 'N').Replace('Ｏ', 'O').Replace('Ｐ', 'P')
                       .Replace('Ｑ', 'Q').Replace('Ｒ', 'R').Replace('Ｓ', 'S').Replace('Ｔ', 'T')
                       .Replace('Ｕ', 'U').Replace('Ｖ', 'V').Replace('Ｗ', 'W').Replace('Ｘ', 'X')
                       .Replace('Ｙ', 'Y').Replace('Ｚ', 'Z');

            text = CjkSpace.Replace(text, string.Empty);
            text = DotSpace.Replace(text, ".");
            text = DigitSpace.Replace(text, string.Empty);
            text = SplitLetter.Replace(text, "$1");
            text = CompareSpace.Replace(text, string.Empty);
            text = TimesSpace.Replace(text, "×");
            text = PercentSpace.Replace(text, string.Empty);
            text = SpaceBeforePunct.Replace(text, string.Empty);
            text = DashLike.Replace(text, "-");
            text = LetterO.Replace(text, "0");
            text = MultiSpace.Replace(text, " ");
            text = LineStartNumber.Replace(text, "$1. ");
            text = text.Replace('•', '·').Replace('　', ' ');
            return text.Trim();
        }

        /// <summary>
        /// 灰度化，小图放大到约 2 倍再识别：Windows OCR 对 ~14px 的小字号很吃力，
        /// 实测同一张图 2 倍灰度放大后，数字和小数点的错误明显减少。
        /// 超大图压到引擎上限以内。
        /// </summary>
        private static BitmapSource Preprocess(BitmapSource source, out double scale)
        {
            var max = OcrEngine.MaxImageDimension;

            // 目标：把文字放大到引擎比较“舒服”的尺寸，大截图本身字已经够大就不放大，省时间省内存
            if (source.PixelWidth <= 1200)
                scale = 2.0;
            else if (source.PixelWidth <= 2400)
                scale = 1.6;
            else if (source.PixelWidth <= 4000)
                scale = 1.25;
            else
                scale = 1.0;

            if (source.PixelWidth * scale > max)
                scale = (double)max / source.PixelWidth;

            var targetWidth = Math.Max(1, (int)Math.Round(source.PixelWidth * scale));
            var targetHeight = Math.Max(1, (int)Math.Round(source.PixelHeight * scale));

            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
                context.DrawImage(source, new Rect(0, 0, targetWidth, targetHeight));
            }

            var rasterized = new RenderTargetBitmap(targetWidth, targetHeight, 96, 96, PixelFormats.Pbgra32);
            rasterized.Render(visual);
            rasterized.Freeze();

            // 转灰度：截图里的 ClearType 彩边和白底彩色会被抹平，识别更稳
            var gray = new FormatConvertedBitmap(rasterized, PixelFormats.Gray8, null, 0);
            gray.Freeze();
            return gray;
        }

        private static byte[] EncodePng(BitmapSource source)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(source));
            using (var memory = new MemoryStream())
            {
                encoder.Save(memory);
                return memory.ToArray();
            }
        }
    }
}
