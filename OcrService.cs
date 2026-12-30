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

        /// <summary>本次选了 Paddle 但外置插件缺失（未安装/未找到），需要引导用户去设置或下载。</summary>
        public bool PaddleMissingPlugin { get; set; }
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

        /// <summary>当前选用的识别引擎：windows（系统自带）或 paddle（本地 PaddleOCR V5）。</summary>
        public static string PreferredEngine { get; set; } = "windows";

        /// <summary>外置 Paddle 组件目录；留空 = exe 同级 `PaddleOCR\`。</summary>
        public static string PaddleFolder { get; set; } = "";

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

        /// <summary>
        /// 识别图片。<paramref name="engine"/> 可单次强制指定 "windows" / "paddle"；留空则用全局首选引擎。
        /// </summary>
        public static async Task<OcrOutcome> RecognizeAsync(BitmapSource source, string engine = null)
        {
            var usePaddle = (string.IsNullOrWhiteSpace(engine) ? PreferredEngine : engine) == "paddle";

            if (usePaddle)
            {
                // BitmapSource 归 UI 线程持有：PNG 编码在当前（UI）线程完成，后台线程只拿字节流送 Paddle，
                // 避免跨线程访问 BitmapFrameDecode 抛 “另一个线程拥有该对象”。
                byte[] png;
                try
                {
                    png = EncodePng(source);
                }
                catch (Exception ex)
                {
                    Log.Write("paddle encode fallback to windows: " + ex.Message);
                    return await WindowsRecognizeAsync(source);
                }

                var paddle = await System.Threading.Tasks.Task.Run(() => PaddleOcrBackend.Recognize(source, png));
                paddle.PaddleMissingPlugin = PaddleOcrBackend.IsMissingPlugin;
                if (string.IsNullOrEmpty(paddle.Failure))
                    return paddle;

                // Paddle 初始化或识别失败时自动回退到 Windows 自带引擎，保证功能仍可用
                Log.Write("paddle ocr fallback to windows: " + paddle.Failure);
                var win = await WindowsRecognizeAsync(source);
                win.PaddleMissingPlugin = paddle.PaddleMissingPlugin;
                if (!string.IsNullOrEmpty(win.Failure))
                    win.Failure = "PaddleOCR：" + paddle.Failure + "；Windows OCR：" + win.Failure;
                return win;
            }

            return await WindowsRecognizeAsync(source);
        }

        private static async Task<OcrOutcome> WindowsRecognizeAsync(BitmapSource source)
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
                var prepared = Preprocess(source, out var scale, out var pad);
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
                                    X = Math.Max(0, minX / scale - pad),
                                    Y = Math.Max(0, minY / scale - pad),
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

        internal static string Tidy(string text)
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
        private static BitmapSource Preprocess(BitmapSource source, out double scale, out double pad)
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

            // 四周补一圈白边：文字贴边时引擎的版面行会断掉，补留白后整行才能被完整读出来（按原图像素计）。
            pad = 16;
            var paddedWidth = source.PixelWidth + pad * 2;
            var paddedHeight = source.PixelHeight + pad * 2;

            var targetWidth = Math.Max(1, (int)Math.Round(paddedWidth * scale));
            var targetHeight = Math.Max(1, (int)Math.Round(paddedHeight * scale));

            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                context.DrawRectangle(Brushes.White, null, new Rect(0, 0, targetWidth, targetHeight));
                RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
                context.DrawImage(source,
                    new Rect(pad * scale, pad * scale, source.PixelWidth * scale, source.PixelHeight * scale));
            }

            var rasterized = new RenderTargetBitmap(targetWidth, targetHeight, 96, 96, PixelFormats.Pbgra32);
            rasterized.Render(visual);
            rasterized.Freeze();

            // 转灰度：截图里的 ClearType 彩边和白底彩色会被抹平，识别更稳
            var gray = new FormatConvertedBitmap(rasterized, PixelFormats.Gray8, null, 0);
            gray.Freeze();

            // 浅色背景再二值化：去掉灰阶抗锯齿，细笔画（如「本」）不至于被连成别的字；
            // 深色背景图保持灰度，避免反相后文字消失。
            return IsLightBackground(gray) ? Binarize(gray) : gray;
        }

        /// <summary>整图灰度均值偏亮（≥128）视为浅色背景。</summary>
        private static bool IsLightBackground(BitmapSource gray)
        {
            var w = gray.PixelWidth;
            var h = gray.PixelHeight;
            var stride = w;
            var pixels = new byte[h * stride];
            gray.CopyPixels(pixels, stride, 0);

            long sum = 0;
            foreach (var b in pixels)
                sum += b;

            return sum / (double)pixels.Length >= 128.0;
        }

        /// <summary>固定阈值二值化：暗于 150 的笔画压成纯黑，其余纯白。</summary>
        private static BitmapSource Binarize(BitmapSource gray)
        {
            var w = gray.PixelWidth;
            var h = gray.PixelHeight;
            var stride = w;
            var pixels = new byte[h * stride];
            gray.CopyPixels(pixels, stride, 0);

            const byte threshold = 150;
            for (var i = 0; i < pixels.Length; i++)
                pixels[i] = pixels[i] < threshold ? (byte)0 : (byte)255;

            var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Gray8, null, pixels, stride);
            result.Freeze();
            return result;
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

    /// <summary>
    /// 微信式按字连选：把每一行的文字在该行定位框内等宽切成一个个字槽，
    /// 命中到具体的「行 + 槽位」，再按阅读顺序取起止之间的连续文字（可跨行）。
    /// 纯几何/文本辅助，不碰 UI 控件。
    /// </summary>
    internal static class OcrTextSelect
    {
        public sealed class Hit
        {
            public int Line;
            public int Slot;
        }

        /// <summary>点在图上命中到的字；点在空白处返回 null。</summary>
        public static Hit HitTest(IList<OcrLineBox> lines, IList<Rect> bands, Point p)
        {
            if (lines == null || bands == null || lines.Count == 0)
                return null;

            // 优先：点落在某个有字的行框内
            for (var i = 0; i < lines.Count; i++)
            {
                if (bands[i].Contains(p))
                {
                    var hit = NewHit(lines[i], bands[i], i, p.X);
                    if (hit != null)
                        return hit;
                }
            }

            // 点落在文字旁边一点：按中心距离就近找一行有字的
            var best = -1;
            var bestDist = double.MaxValue;
            for (var i = 0; i < lines.Count; i++)
            {
                if ((lines[i].Text?.Length ?? 0) <= 0)
                    continue;

                var b = bands[i];
                var cx = b.X + b.Width / 2;
                var cy = b.Y + b.Height / 2;
                var d = Math.Sqrt((cx - p.X) * (cx - p.X) + (cy - p.Y) * (cy - p.Y));
                if (d < bestDist)
                {
                    bestDist = d;
                    best = i;
                }
            }

            if (best < 0)
                return null;

            var nearest = bands[best];
            // 离最近一行垂直方向太远就不硬选，避免点到空白也带出文字
            if (Math.Abs(p.Y - (nearest.Y + nearest.Height / 2)) > nearest.Height * 1.5 + 18)
                return null;

            return NewHit(lines[best], nearest, best, p.X);
        }

        private static Hit NewHit(OcrLineBox line, Rect band, int lineIndex, double x)
        {
            var n = line.Text?.Length ?? 0;
            if (n <= 0)
                return null;

            var slotW = band.Width / n;
            var slot = (int)Math.Floor((x - band.X) / slotW);
            slot = Math.Clamp(slot, 0, n - 1);
            return new Hit { Line = lineIndex, Slot = slot };
        }

        /// <summary>起止两点之间（含）的连续文字，按阅读顺序拼接，跨行用换行连接。</summary>
        public static string SelectedText(IList<OcrLineBox> lines, Hit a, Hit b)
        {
            if (lines == null || a == null || b == null)
                return string.Empty;

            var start = FlatIndex(lines, a);
            var end = FlatIndex(lines, b);
            if (start > end)
                (start, end) = (end, start);

            var sb = new StringBuilder();
            for (var i = 0; i < lines.Count; i++)
            {
                var n = lines[i].Text?.Length ?? 0;
                if (n <= 0)
                    continue;

                var lineStart = FlatIndex(lines, new Hit { Line = i, Slot = 0 });
                var lineEnd = lineStart + n - 1;
                var s = Math.Max(lineStart, start);
                var e = Math.Min(lineEnd, end);
                if (e < s)
                    continue;

                if (sb.Length > 0)
                    sb.AppendLine();
                sb.Append(lines[i].Text.Substring(s - lineStart, e - s + 1));
            }

            return sb.ToString();
        }

        /// <summary>是否有选中内容（两个命中点都有效即有选中，单击至少选中一个字）。</summary>
        public static bool HasSelection(Hit a, Hit b) => a != null && b != null;

        private static int FlatIndex(IList<OcrLineBox> lines, Hit hit)
        {
            var idx = 0;
            for (var i = 0; i < hit.Line; i++)
                idx += lines[i].Text?.Length ?? 0;
            return idx + hit.Slot;
        }
    }
}
