using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;
using Keys = System.Windows.Forms.Keys;

namespace PinOCR
{
    public partial class App : Application
    {
        private const string MutexName = "PinOCR.SingleInstance.v1";

        private Mutex _mutex;
        private TrayIconHost _tray;
        private HotKeyHost _hotkeys;
        private Settings _settings;
        private readonly List<string> _hotkeyNotes = new List<string>();
        private string _snipShortcut = "托盘菜单";
        private string _autoShotShortcut = "托盘菜单";
        private bool _autoSnipChanged;
        private bool _autoOcrChanged;
        private bool _autoShotChanged;
        private int _pasteCount;

        // 定时自动截图状态
        private System.Windows.Threading.DispatcherTimer _autoShotTimer;
        private string _autoShotDir;
        private int _autoShotIndex;
        private int _autoShotTotal;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            bool createdNew;
            // 正常情况用固定互斥体保证单实例；自动化测试时可用 PINOCR_MUTEX 起一个独立实例，互不干扰
            var mutexName = Environment.GetEnvironmentVariable("PINOCR_MUTEX");
            if (string.IsNullOrWhiteSpace(mutexName))
                mutexName = MutexName;
            _mutex = new Mutex(true, mutexName, out createdNew);
            if (!createdNew)
            {
                MessageBox.Show("贴图识字已经在运行了。\n用任务栏右下角的托盘图标，或右键托盘图标 → 快捷键设置 查看当前热键。",
                    "贴图识字", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }

            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            // 所有对话框/工具窗口统一使用 exe 内嵌的应用图标
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
                new RoutedEventHandler((s, e) => AppIcon.Apply(s as Window)));

            _settings = Settings.Load();
            Tips.Enabled = _settings.NewbieTips;

            // 用户设的热键优先；如果被别的程序占用，截图热键退回到候选列表，其余给提示
            if (!RegisterAll(_settings, true, out var error) && !string.IsNullOrEmpty(error))
                _hotkeyNotes.Add(error);

            if (_autoSnipChanged || _autoOcrChanged || _autoShotChanged)
            {
                _autoSnipChanged = false;
                _autoOcrChanged = false;
                _autoShotChanged = false;
                _settings.Save();
                Log.Write("hotkey auto-switched to snip=" + _settings.Snip.Text + " ocr=" + _settings.Ocr.Text
                          + " autosnip=" + _settings.AutoSnip.Text);
            }

            _tray = new TrayIconHost(StartSnip, PasteFromClipboard, OcrClipboard, StartAutoShot, ShowHotkeySettings, ShowHelp, ShowAbout, ExitApp, _settings,
                ToggleAutoPin, ToggleNewbieTips);

            // 命令行：--pin <图片路径> / --ocr <图片路径>，便于自动化验证
            HandleCommandLine(e.Args);
        }

        /// <summary>
        /// 注册三个热键。snipFallback=true 时，若用户的截图热键被占用就依次试内置候选，
        /// 保证至少有一个能用的截图键（换键的事情通过托盘菜单「快捷键设置」随时可改）。
        /// </summary>
        private bool RegisterAll(Settings settings, bool snipFallback, out string error)
        {
            error = null;

            _hotkeys?.Dispose();
            _hotkeys = new HotKeyHost();

            var snipOk = _hotkeys.Register(settings.Snip.Modifiers, settings.Snip.VirtualKey,
                "截图并贴图 " + settings.Snip.Text, StartSnip);
            var snipLabel = settings.Snip.Text;

            if (!snipOk && snipFallback)
            {
                var candidates = new List<HotkeySpec>
                {
                    new HotkeySpec { Modifiers = 0, VirtualKey = Keys.F1 },
                    new HotkeySpec { Modifiers = HotkeySpec.MOD_CONTROL | HotkeySpec.MOD_ALT, VirtualKey = Keys.A },
                    new HotkeySpec { Modifiers = HotkeySpec.MOD_CONTROL | HotkeySpec.MOD_SHIFT, VirtualKey = Keys.A },
                    new HotkeySpec { Modifiers = HotkeySpec.MOD_CONTROL | HotkeySpec.MOD_ALT, VirtualKey = Keys.S },
                    new HotkeySpec { Modifiers = HotkeySpec.MOD_CONTROL | HotkeySpec.MOD_ALT, VirtualKey = Keys.Q },
                    new HotkeySpec { Modifiers = 0, VirtualKey = Keys.F2 }
                };

                foreach (var candidate in candidates)
                {
                    if (candidate.Text == settings.Snip.Text)
                        continue;

                    if (_hotkeys.Register(candidate.Modifiers, candidate.VirtualKey, "截图并贴图 " + candidate.Text, StartSnip))
                    {
                        snipOk = true;
                        snipLabel = candidate.Text;
                        // 自动换的键要写回设置，否则设置窗口里显示的是没生效的那个组合
                        settings.Snip = candidate;
                        _autoSnipChanged = true;
                        break;
                    }
                }
            }

            if (!snipOk)
                error = "截图热键「" + settings.Snip.Text + "」已被其他程序占用（错误码 1409），可在托盘菜单「快捷键设置」里换一个。";

            _snipShortcut = snipOk ? snipLabel : "托盘菜单";

            if (!_hotkeys.Register(settings.Paste.Modifiers, settings.Paste.VirtualKey, "贴图 " + settings.Paste.Text, PasteFromClipboard))
                error = Append(error, "贴图热键「" + settings.Paste.Text + "」已被其他程序占用。");

            var ocrOk = _hotkeys.Register(settings.Ocr.Modifiers, settings.Ocr.VirtualKey,
                "识别剪贴板图片 " + settings.Ocr.Text, OcrClipboard);

            // 识别热键同样允许在启动时自动退让一次：F4 这类单键很容易被输入法/办公软件占住
            if (!ocrOk && snipFallback)
            {
                var ocrCandidates = new List<HotkeySpec>
                {
                    new HotkeySpec { Modifiers = HotkeySpec.MOD_CONTROL | HotkeySpec.MOD_ALT, VirtualKey = Keys.O },
                    new HotkeySpec { Modifiers = 0, VirtualKey = Keys.F5 },
                    new HotkeySpec { Modifiers = 0, VirtualKey = Keys.F6 },
                    new HotkeySpec { Modifiers = HotkeySpec.MOD_CONTROL | HotkeySpec.MOD_ALT, VirtualKey = Keys.I }
                };

                foreach (var candidate in ocrCandidates)
                {
                    if (candidate.Text == settings.Ocr.Text)
                        continue;

                    if (_hotkeys.Register(candidate.Modifiers, candidate.VirtualKey, "识别剪贴板图片 " + candidate.Text, OcrClipboard))
                    {
                        ocrOk = true;
                        settings.Ocr = candidate;
                        _autoOcrChanged = true;
                        break;
                    }
                }
            }

            if (!ocrOk)
                error = Append(error, "识别热键「" + settings.Ocr.Text + "」已被其他程序占用。");

            var autoOk = _hotkeys.Register(settings.AutoSnip.Modifiers, settings.AutoSnip.VirtualKey,
                "自动截图 " + settings.AutoSnip.Text, StartAutoShot);
            var autoLabel = settings.AutoSnip.Text;

            if (!autoOk && snipFallback)
            {
                var autoCandidates = new List<HotkeySpec>
                {
                    new HotkeySpec { Modifiers = HotkeySpec.MOD_CONTROL | HotkeySpec.MOD_ALT, VirtualKey = Keys.F1 },
                    new HotkeySpec { Modifiers = 0, VirtualKey = Keys.F7 },
                    new HotkeySpec { Modifiers = HotkeySpec.MOD_CONTROL | HotkeySpec.MOD_ALT, VirtualKey = Keys.F7 }
                };

                foreach (var candidate in autoCandidates)
                {
                    if (candidate.Text == settings.AutoSnip.Text)
                        continue;

                    if (_hotkeys.Register(candidate.Modifiers, candidate.VirtualKey, "自动截图 " + candidate.Text, StartAutoShot))
                    {
                        autoOk = true;
                        autoLabel = candidate.Text;
                        settings.AutoSnip = candidate;
                        _autoShotChanged = true;
                        break;
                    }
                }
            }

            _autoShotShortcut = autoOk ? autoLabel : "托盘菜单";
            if (!autoOk)
                error = Append(error, "自动截图热键「" + settings.AutoSnip.Text + "」已被其他程序占用。");

            return snipOk;
        }

        private static string Append(string existing, string message)
            => string.IsNullOrEmpty(existing) ? message : existing + "\n" + message;

        /// <summary>从设置窗口调用：注册成功才落盘，失败回滚成原来的组合。</summary>
        private string ApplySettings(Settings next)
        {
            var previous = _settings;

            if (RegisterAll(next, false, out var error) && string.IsNullOrEmpty(error))
            {
                _settings = next;
                Tips.Enabled = next.NewbieTips;
                next.Save();
                _tray?.SetShortcuts(_snipShortcut, next.Paste.Text, next.Ocr.Text, _autoShotShortcut);
                _tray?.SetFlags(next.AutoPinAfterSnip, next.NewbieTips);
                _hotkeyNotes.Clear();
                return null;
            }

            RegisterAll(previous, true, out _);
            Tips.Enabled = previous.NewbieTips;
            _tray?.SetShortcuts(_snipShortcut, previous.Paste.Text, previous.Ocr.Text, _autoShotShortcut);
            _tray?.SetFlags(previous.AutoPinAfterSnip, previous.NewbieTips);
            return error ?? "热键注册失败，请换一个组合。";
        }

        private void ShowHotkeySettings()
        {
            var window = new HotkeyWindow(_settings, ApplySettings);
            window.ShowDialog();
        }

        private void HandleCommandLine(string[] args)
        {
            if (args == null || args.Length == 0)
                return;

            // 自动化验证用：--scroll x,y,w,h 直接进滚动截图；--autoshot 直接开始定时连拍
            for (var i = 0; i < args.Length; i++)
            {
                var name = args[i].ToLowerInvariant().TrimStart('-');
                if (name == "scroll" && i + 1 < args.Length && TryParseRect(args[i + 1], out var rect))
                {
                    ScrollCapture.Start(rect);
                    return;
                }

                if (name == "autoshot")
                {
                    Dispatcher.BeginInvoke(new Action(StartAutoShot),
                        System.Windows.Threading.DispatcherPriority.Background);
                    return;
                }
            }

            foreach (var raw in args)
            {
                if (raw.ToLowerInvariant().TrimStart('-') == "settings")
                {
                    ShowHotkeySettings();
                    return;
                }
            }

            for (var i = 0; i < args.Length - 1; i++)
            {
                var flag = args[i].ToLowerInvariant().TrimStart('-');
                if (flag != "pin" && flag != "ocr")
                    continue;

                var path = args[i + 1];
                if (!File.Exists(path))
                    continue;

                try
                {
                    var image = ScreenCapture.FromFile(path);
                    if (flag == "pin")
                    {
                        var cursor = Native.GetCursorPosition();
                        PinImage(image, cursor.X + 60, cursor.Y + 60);
                    }
                    else
                    {
                        var ignored = RunOcrOnImage(image);
                    }
                }
                catch (Exception ex)
                {
                    Toast.Show("打开图片失败：" + ex.Message);
                }
            }
        }

        private static bool TryParseRect(string text, out System.Drawing.Rectangle rect)
        {
            rect = System.Drawing.Rectangle.Empty;
            var parts = (text ?? string.Empty).Split(',');
            if (parts.Length != 4)
                return false;

            if (!int.TryParse(parts[0], out var x) || !int.TryParse(parts[1], out var y)
                || !int.TryParse(parts[2], out var w) || !int.TryParse(parts[3], out var h))
                return false;

            rect = new System.Drawing.Rectangle(x, y, Math.Max(40, w), Math.Max(40, h));
            return true;
        }

        private void StartSnip()
        {
            try
            {
                var cursor = Native.GetCursorPosition();
                var monitor = Native.GetMonitorBounds(cursor);
                var scale = Native.GetScaleForPoint(cursor);
                var shot = ScreenCapture.Capture(monitor);

                var overlay = new SnipOverlay(shot, monitor, scale, _settings.AutoPinAfterSnip);

                // 截图期间临时独占 Esc：overlay 常常拿不到键盘焦点（热键唤起、无边框置顶窗口），
                // 靠窗体的 PreviewKeyDown 收不到，这里用全局热键保证 Esc 一定能取消。
                HotKeyHost cancelKeys = null;
                try
                {
                    cancelKeys = new HotKeyHost();
                    if (!cancelKeys.Register(0, Keys.Escape, "取消框选 Esc", () => overlay.Close()))
                    {
                        cancelKeys.Dispose();
                        cancelKeys = null;
                    }
                }
                catch
                {
                    cancelKeys = null;
                }

                overlay.Closed += (s, e) => cancelKeys?.Dispose();

                overlay.Completed += physical =>
                {
                    var relative = new Int32Rect(
                        physical.X - monitor.X,
                        physical.Y - monitor.Y,
                        physical.Width,
                        physical.Height);

                    var cropped = ScreenCapture.Crop(shot, relative);
                    var copied = TrySetClipboardImage(cropped);

                    // 设置里可以选择“截完只进剪贴板、不自动贴屏”（截图给别的软件用时更方便）
                    if (_settings.AutoPinAfterSnip)
                    {
                        PinImage(cropped, physical.X, physical.Y);
                        Tips.Show(copied
                                ? "已贴图，鼠标停上去右键即可识别文字、圈画批注\n双击 / Esc 可关闭这张贴图"
                                : "已贴图（剪贴板被占用，未复制），鼠标停上去右键可识别文字\n双击 / Esc 可关闭这张贴图",
                            physical.X, physical.Y);
                    }
                    else
                    {
                        // 只复制模式：这是“功能反馈”而不是教学提示，新手模式关掉也照常显示一句
                        Toast.Show(copied
                                ? "已复制到剪贴板，Ctrl+V 粘贴到目标软件\n想直接贴到屏幕就按 " + _settings.Paste.Text
                                : "截图失败：剪贴板被其他程序占用，稍等再试一次",
                            physical.X, physical.Y);
                    }
                };

                overlay.Show();
            }
            catch (Exception ex)
            {
                Toast.Show("截图失败：" + ex.Message);
            }
        }

        private void PasteFromClipboard()
        {
            var image = GetClipboardImage();
            if (image == null)
            {
                Toast.Show("剪贴板里没有图片。先截图（" + _settings.Snip.Text + "）或在别处复制一张图片。");
                return;
            }

            var cursor = Native.GetCursorPosition();
            var offset = 20 + (_pasteCount++ % 6) * 24;
            PinImage(image, cursor.X + offset, cursor.Y + offset);
        }

        private async void OcrClipboard()
        {
            var image = GetClipboardImage();
            if (image == null)
            {
                Toast.Show("剪贴板里没有图片。先复制一张图，再按 " + _settings.Ocr.Text + "。");
                return;
            }

            await RunOcrOnImage(image);
        }

        private async System.Threading.Tasks.Task RunOcrOnImage(System.Windows.Media.Imaging.BitmapSource image)
        {
            var outcome = await OcrService.RecognizeAsync(image);

            if (!string.IsNullOrEmpty(outcome.Failure))
            {
                Toast.Show("识别失败：" + outcome.Failure);
                return;
            }

            if (string.IsNullOrWhiteSpace(outcome.Text))
            {
                Toast.Show("没识别到文字。图片可能只有图形，或文字太小、太模糊。");
                return;
            }

            var copied = TrySetClipboardText(outcome.Text);
            new OcrResultWindow(outcome, copied).Show();
            if (copied)
                Toast.Show("已识别 " + outcome.LineCount + " 行，文字已复制");
        }

        private void PinImage(System.Windows.Media.Imaging.BitmapSource image, double physicalX, double physicalY)
        {
            var window = new PinnedWindow(image, physicalX, physicalY);
            window.Show();
        }

        private void ShowHelp()
        {
            var window = new HelpWindow(_settings, SetNewbieTips, ShowHotkeySettings, ShowAbout, _hotkeyNotes)
            {
                Owner = null
            };
            window.ShowDialog();
        }

        /// <summary>新手模式开关：托盘、使用说明里的勾选框、设置窗口共用这一个落点。</summary>
        private void SetNewbieTips(bool enabled)
        {
            if (_settings.NewbieTips == enabled)
                return;

            _settings.NewbieTips = enabled;
            Tips.Enabled = enabled;
            _settings.Save();
            _tray?.SetFlags(_settings.AutoPinAfterSnip, enabled);
        }

        private void ToggleNewbieTips()
        {
            SetNewbieTips(!_settings.NewbieTips);
            Toast.Show(_settings.NewbieTips
                ? "新手模式已开：贴图、批注时会显示操作提示"
                : "新手模式已关：不再弹操作提示，报错提示照旧");
        }

        private void ToggleAutoPin()
        {
            _settings.AutoPinAfterSnip = !_settings.AutoPinAfterSnip;
            _settings.Save();
            _tray?.SetFlags(_settings.AutoPinAfterSnip, _settings.NewbieTips);
            Toast.Show(_settings.AutoPinAfterSnip
                ? "截图后会直接贴到屏幕"
                : "截图后只进剪贴板，不再自动贴屏；想贴屏按 " + _settings.Paste.Text);
        }

        /// <summary>
        /// 定时自动截图：按一次开始连拍（第一张立刻拍，之后按间隔），再按一次停。
        /// 目录/间隔/张数都取自设置，默认 exe 同目录、1 秒一张、共 10 张。
        /// </summary>
        private void StartAutoShot()
        {
            if (_autoShotTimer != null)
            {
                StopAutoShot(true);
                return;
            }

            var dir = string.IsNullOrWhiteSpace(_settings.AutoShotFolder)
                ? (Path.GetDirectoryName(Environment.ProcessPath) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures))
                : _settings.AutoShotFolder;

            try
            {
                Directory.CreateDirectory(dir);
            }
            catch (Exception ex)
            {
                Toast.Show("自动截图的保存文件夹不可用：" + ex.Message);
                return;
            }

            _autoShotDir = dir;
            _autoShotIndex = 0;
            _autoShotTotal = Math.Max(1, Math.Min(999, _settings.AutoShotCount));
            var seconds = Math.Max(1, _settings.AutoShotIntervalSeconds);

            _autoShotTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(seconds)
            };
            _autoShotTimer.Tick += (s, e) => AutoShotTick();
            _autoShotTimer.Start();

            Toast.Show("开始自动截图：共 " + _autoShotTotal + " 张，每 " + seconds + " 秒一张\n保存到 " + dir
                       + "\n再按一次「" + _settings.AutoSnip.Text + "」可随时停止");

            AutoShotTick();
        }

        private void AutoShotTick()
        {
            if (_autoShotTimer == null)
                return;

            try
            {
                var bounds = System.Windows.Forms.SystemInformation.VirtualScreen;
                var image = ScreenCapture.Capture(bounds);
                var name = "自动截图_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png";
                ScreenCapture.SavePng(image, Path.Combine(_autoShotDir, name));
            }
            catch (Exception ex)
            {
                Log.Write("auto shot failed: " + ex.Message);
                Toast.Show("自动截图失败：" + ex.Message);
                StopAutoShot(false);
                return;
            }

            _autoShotIndex++;
            if (_autoShotIndex >= _autoShotTotal)
                StopAutoShot(false);
        }

        private void StopAutoShot(bool byUser)
        {
            if (_autoShotTimer == null)
                return;

            _autoShotTimer.Stop();
            _autoShotTimer = null;

            var done = _autoShotIndex;
            Toast.Show(byUser
                ? "自动截图已停止，已保存 " + done + " 张到 " + _autoShotDir
                : "自动截图完成：共 " + done + " 张，保存在 " + _autoShotDir);

            OnAutoShotFinished?.Invoke(done, _autoShotDir);
        }

        /// <summary>给自动化测试/后续扩展留的钩子。</summary>
        internal static Action<int, string> OnAutoShotFinished;

        private void ShowAbout()
        {
            PinnedWindow.ShowAboutWindow();
        }

        private void ExitApp()
        {
            _hotkeys?.Dispose();
            _tray?.Dispose();
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _hotkeys?.Dispose();
            _tray?.Dispose();
            _mutex?.Dispose();
            base.OnExit(e);
        }

        // ---- 剪贴板 ----

        private static System.Windows.Media.Imaging.BitmapSource GetClipboardImage()
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    if (Clipboard.ContainsImage())
                    {
                        var image = Clipboard.GetImage();
                        if (image != null)
                        {
                            image.Freeze();
                            return image;
                        }
                    }

                    if (Clipboard.ContainsFileDropList())
                    {
                        foreach (string path in Clipboard.GetFileDropList())
                        {
                            if (!File.Exists(path))
                                continue;

                            var extension = Path.GetExtension(path).ToLowerInvariant();
                            var wanted = new List<string> { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff" };
                            if (wanted.Contains(extension))
                                return ScreenCapture.FromFile(path);
                        }
                    }

                    return null;
                }
                catch
                {
                    Thread.Sleep(60);
                }
            }

            return null;
        }

        private static bool TrySetClipboardImage(System.Windows.Media.Imaging.BitmapSource image)
            => ClipboardHelper.SetImage(image);

        private static bool TrySetClipboardText(string text) => ClipboardHelper.SetText(text);
    }
}



