using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Input;
using Keys = System.Windows.Forms.Keys;

namespace PinOCR
{
    /// <summary>一个全局热键：修饰键 + 主键，文本形如 "Ctrl+Alt+A"。</summary>
    internal sealed class HotkeySpec
    {
        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_WIN = 0x0008;

        public uint Modifiers { get; set; }
        public Keys VirtualKey { get; set; }

        public bool IsValid => VirtualKey != Keys.None;

        public string Text => Format(Modifiers, VirtualKey);

        public static HotkeySpec Parse(string text, HotkeySpec fallback)
        {
            return TryParse(text, out var spec) ? spec : fallback;
        }

        public static bool TryParse(string text, out HotkeySpec spec)
        {
            spec = null;
            if (string.IsNullOrWhiteSpace(text))
                return false;

            var parts = text.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
                return false;

            uint modifiers = 0;
            for (var i = 0; i < parts.Length - 1; i++)
            {
                switch (parts[i].Trim().ToLowerInvariant())
                {
                    case "ctrl":
                    case "control":
                        modifiers |= MOD_CONTROL;
                        break;
                    case "alt":
                        modifiers |= MOD_ALT;
                        break;
                    case "shift":
                        modifiers |= MOD_SHIFT;
                        break;
                    case "win":
                    case "windows":
                        modifiers |= MOD_WIN;
                        break;
                    default:
                        return false;
                }
            }

            var keyText = parts[parts.Length - 1].Trim();
            if (keyText.Length == 0)
                return false;

            Keys key;
            if (!Enum.TryParse(keyText, true, out key))
            {
                // 单字符（A~Z / 0~9）也能认
                if (keyText.Length == 1 && char.IsLetterOrDigit(keyText[0]))
                    key = (Keys)char.ToUpperInvariant(keyText[0]);
                else
                    return false;
            }

            if (key == Keys.None)
                return false;

            spec = new HotkeySpec { Modifiers = modifiers, VirtualKey = key };
            return true;
        }

        /// <summary>从界面按键事件生成：F1~F24 允许不带修饰键，其余必须带 Ctrl/Alt/Shift/Win。</summary>
        public static bool TryFromKeyEvent(Key key, ModifierKeys modifiers, out HotkeySpec spec)
        {
            spec = null;

            if (key == Key.None || key == Key.LeftCtrl || key == Key.RightCtrl ||
                key == Key.LeftAlt || key == Key.RightAlt ||
                key == Key.LeftShift || key == Key.RightShift ||
                key == Key.LWin || key == Key.RWin)
                return false;

            var virtualKey = KeyInterop.VirtualKeyFromKey(key);
            if (virtualKey <= 0)
                return false;

            uint mods = 0;
            if ((modifiers & ModifierKeys.Control) != 0) mods |= MOD_CONTROL;
            if ((modifiers & ModifierKeys.Alt) != 0) mods |= MOD_ALT;
            if ((modifiers & ModifierKeys.Shift) != 0) mods |= MOD_SHIFT;
            if ((modifiers & ModifierKeys.Windows) != 0) mods |= MOD_WIN;

            var winFormsKey = (Keys)virtualKey;
            var isFunctionKey = winFormsKey >= Keys.F1 && winFormsKey <= Keys.F24;

            if (mods == 0 && !isFunctionKey)
                return false;

            spec = new HotkeySpec { Modifiers = mods, VirtualKey = winFormsKey };
            return true;
        }

        public static string Format(uint modifiers, Keys key)
        {
            var builder = new StringBuilder();
            if ((modifiers & MOD_CONTROL) != 0) builder.Append("Ctrl+");
            if ((modifiers & MOD_ALT) != 0) builder.Append("Alt+");
            if ((modifiers & MOD_SHIFT) != 0) builder.Append("Shift+");
            if ((modifiers & MOD_WIN) != 0) builder.Append("Win+");
            builder.Append(KeyName(key));
            return builder.ToString();
        }

        private static string KeyName(Keys key)
        {
            if (key >= Keys.D0 && key <= Keys.D9)
                return ((char)('0' + (key - Keys.D0))).ToString();

            if (key >= Keys.A && key <= Keys.Z)
                return key.ToString();

            var name = key.ToString();
            if (name.StartsWith("Oem", StringComparison.Ordinal))
                return name;

            // PrintScreen / PageUp 这类英文名保持原样即可
            return name;
        }
    }

    /// <summary>用户设置：三个热键，存 %APPDATA%\PinOCR\settings.ini。</summary>
    internal sealed class Settings
    {
        // 默认：F1 截图并贴图、F3 贴剪贴板图片、F4 识别剪贴板图片
        // （识别键原先用 Ctrl+Insert，那正是 Windows 传统的「复制」别名，浏览器、划词工具、
        //   鼠标手势都会共用它，结果一点复制就把识别功能唤起来，故改成 F4）
        public HotkeySpec Snip { get; set; } = new HotkeySpec { Modifiers = 0, VirtualKey = Keys.F1 };
        public HotkeySpec Paste { get; set; } = new HotkeySpec { Modifiers = 0, VirtualKey = Keys.F3 };
        public HotkeySpec Ocr { get; set; } = new HotkeySpec { Modifiers = 0, VirtualKey = Keys.F4 };

        /// <summary>自动截图保存目录；留空 = exe 所在目录。</summary>
        public string AutoShotFolder { get; set; } = string.Empty;

        /// <summary>自动截图间隔（秒），最小 1。</summary>
        public int AutoShotIntervalSeconds { get; set; } = 1;

        /// <summary>自动截图张数，1~999。</summary>
        public int AutoShotCount { get; set; } = 10;

        /// <summary>自动点击截图：一共点几次（每次点完拍一张），1~999。</summary>
        public int AutoClickCount { get; set; } = 10;

        /// <summary>自动点击截图：点完等多久再拍（毫秒），100~10000。</summary>
        public int AutoClickSettleMs { get; set; } = 700;

        /// <summary>截图完成后是否直接贴到屏幕上。false = 只复制到剪贴板，留给你自己 Ctrl+V。</summary>
        public bool AutoPinAfterSnip { get; set; } = true;

        /// <summary>新手模式：显示“已贴图”“批注中”这类操作提示。关掉后提示不再弹，界面更干净。</summary>
        public bool NewbieTips { get; set; } = true;

        /// <summary>开机后自动启动（写入当前用户注册表 Run 键）。默认开启。</summary>
        public bool AutoStart { get; set; } = true;

        /// <summary>识别引擎：windows=系统自带 OCR；paddle=本地 PaddleOCR V5。</summary>
        public string OcrEngine { get; set; } = "windows";

        /// <summary>外置 Paddle 组件目录；留空 = exe 同级 `PaddleOCR\`。</summary>
        public string PaddleFolder { get; set; } = string.Empty;

        private static string Dir
        {
            get
            {
                // 自动化测试用：指定 PINOCR_APPDATA 就把设置挪到那儿，绝不碰用户真实配置
                var over = Environment.GetEnvironmentVariable("PINOCR_APPDATA");
                if (!string.IsNullOrWhiteSpace(over))
                    return over;

                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PinOCR");
            }
        }

        private static string FilePath => Path.Combine(Dir, "settings.ini");

        public static Settings Load()
        {
            var settings = new Settings();

            try
            {
                if (!File.Exists(FilePath))
                    return settings;

                foreach (var raw in File.ReadAllLines(FilePath))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";"))
                        continue;

                    var index = line.IndexOf('=');
                    if (index <= 0)
                        continue;

                    var name = line.Substring(0, index).Trim().ToLowerInvariant();
                    var value = line.Substring(index + 1).Trim();

                    switch (name)
                    {
                        case "snip":
                            settings.Snip = HotkeySpec.Parse(value, settings.Snip);
                            break;
                        case "paste":
                            settings.Paste = HotkeySpec.Parse(value, settings.Paste);
                            break;
                        case "ocr":
                            settings.Ocr = HotkeySpec.Parse(value, settings.Ocr);
                            break;
                        case "autopin":
                            settings.AutoPinAfterSnip = ParseBool(value, settings.AutoPinAfterSnip);
                            break;
                        case "newbie":
                            settings.NewbieTips = ParseBool(value, settings.NewbieTips);
                            break;
                        case "autostart":
                            settings.AutoStart = ParseBool(value, settings.AutoStart);
                            break;
                        case "ochengine":
                            settings.OcrEngine = value == "paddle" ? "paddle" : "windows";
                            break;
                        case "paddlefolder":
                            settings.PaddleFolder = value;
                            break;
                        case "autosnip":
                            // 老版本 ini 里的自动截图热键，1.1.0 起改由贴图右键菜单触发，读到就忽略
                            break;
                        case "autoshotdir":
                            settings.AutoShotFolder = value;
                            break;
                        case "autoshotinterval":
                            settings.AutoShotIntervalSeconds = ParseInt(value, settings.AutoShotIntervalSeconds, 1, 3600);
                            break;
                        case "autoshotcount":
                            settings.AutoShotCount = ParseInt(value, settings.AutoShotCount, 1, 999);
                            break;
                        case "autoclickcount":
                            settings.AutoClickCount = ParseInt(value, settings.AutoClickCount, 1, 999);
                            break;
                        case "autoclicksettle":
                            settings.AutoClickSettleMs = ParseInt(value, settings.AutoClickSettleMs, 100, 10000);
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Write("settings load failed: " + ex.Message);
            }

            return settings;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var lines = new List<string>
                {
                    "# 贴图识字设置；改完存盘重开程序也生效",
                    "snip=" + Snip.Text,
                    "paste=" + Paste.Text,
                    "ocr=" + Ocr.Text,
                    "# autopin=1 截图后直接贴到屏幕；0 只复制到剪贴板（自己 Ctrl+V 到别的软件）",
                    "autopin=" + (AutoPinAfterSnip ? "1" : "0"),
                    "# newbie=1 新手模式，显示操作提示；0 关掉提示，界面更干净",
                    "newbie=" + (NewbieTips ? "1" : "0"),
                    "# autostart=1 开机后自动启动；0 不随开机启动",
                    "autostart=" + (AutoStart ? "1" : "0"),
                    "# ochengine=windows 用系统自带 OCR（轻量离线）；paddle 用外置 PaddleOCR V5（更准，首次加载模型较慢）",
                    "ochengine=" + (OcrEngine == "paddle" ? "paddle" : "windows"),
                    "# paddlefolder=外置 PaddleOCR 文件夹路径；留空 = 程序同级 PaddleOCR\\",
                    "paddlefolder=" + (PaddleFolder ?? string.Empty),
                    "# 定时自动截图：在贴图上右键「自动截图」触发；这里配保存目录（留空 = exe 所在目录）、间隔秒数、张数",
                    "autoshotdir=" + (AutoShotFolder ?? string.Empty),
                    "autoshotinterval=" + Math.Max(1, AutoShotIntervalSeconds),
                    "autoshotcount=" + Math.Max(1, Math.Min(999, AutoShotCount)),
                    "# 自动点击截图（贴图右键 →「自动点击截图」）：点击次数、点完等多少毫秒再拍",
                    "autoclickcount=" + Math.Max(1, Math.Min(999, AutoClickCount)),
                    "autoclicksettle=" + Math.Max(100, Math.Min(10000, AutoClickSettleMs))
                };
                File.WriteAllLines(FilePath, lines, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Log.Write("settings save failed: " + ex.Message);
            }
        }

        public Settings Clone() => new Settings
        {
            Snip = Snip,
            Paste = Paste,
            Ocr = Ocr,
            AutoPinAfterSnip = AutoPinAfterSnip,
            NewbieTips = NewbieTips,
            AutoStart = AutoStart,
            OcrEngine = OcrEngine,
            PaddleFolder = PaddleFolder,
            AutoShotFolder = AutoShotFolder,
            AutoShotIntervalSeconds = AutoShotIntervalSeconds,
            AutoShotCount = AutoShotCount,
            AutoClickCount = AutoClickCount,
            AutoClickSettleMs = AutoClickSettleMs
        };

        private static int ParseInt(string text, int fallback, int min, int max)
        {
            if (!int.TryParse(text, out var value))
                return fallback;

            return Math.Max(min, Math.Min(max, value));
        }

        private static bool ParseBool(string text, bool fallback)
        {
            if (string.IsNullOrWhiteSpace(text))
                return fallback;

            switch (text.Trim().ToLowerInvariant())
            {
                case "1":
                case "true":
                case "yes":
                case "on":
                case "是":
                    return true;
                case "0":
                case "false":
                case "no":
                case "off":
                case "否":
                    return false;
                default:
                    return fallback;
            }
        }
    }
}

