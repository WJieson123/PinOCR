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
        private bool _autoSnipChanged;
        private bool _autoOcrChanged;
        private int _pasteCount;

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
            OcrService.PreferredEngine = _settings.OcrEngine;
            OcrService.PaddleFolder = _settings.PaddleFolder;
            AutoStartManager.Sync(_settings.AutoStart);

            // 用户设的热键优先；如果被别的程序占用，截图热键退回到候选列表，其余给提示
            if (!RegisterAll(_settings, true, out var error) && !string.IsNullOrEmpty(error))
                _hotkeyNotes.Add(error);

            if (_autoSnipChanged || _autoOcrChanged)
            {
                _autoSnipChanged = false;
                _autoOcrChanged = false;
                _settings.Save();
                Log.Write("hotkey auto-switched to snip=" + _settings.Snip.Text + " ocr=" + _settings.Ocr.Text);
            }

            _tray = new TrayIconHost(StartSnip, PasteFromClipboard, OcrClipboard, ShowHotkeySettings, ShowHelp, ShowAbout, ExitApp, _settings,
                ToggleAutoPin, ToggleNewbieTips);

            PinnedWindow.OpenSettings = ShowHotkeySettings;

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
                OcrService.PreferredEngine = next.OcrEngine;
                OcrService.PaddleFolder = next.PaddleFolder;
                next.Save();
                AutoStartManager.Sync(next.AutoStart);
                _tray?.SetShortcuts(_snipShortcut, next.Paste.Text, next.Ocr.Text);
                _tray?.SetFlags(next.AutoPinAfterSnip, next.NewbieTips);
                _hotkeyNotes.Clear();
                return null;
            }

            RegisterAll(previous, true, out _);
            Tips.Enabled = previous.NewbieTips;
            _tray?.SetShortcuts(_snipShortcut, previous.Paste.Text, previous.Ocr.Text);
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

            // 自动化验证用：--scroll x,y,w,h 进滚动截图；--autoshot x,y,w,h 定时连拍；
            // --clickshot x,y,w,h,cx,cy 以该区域 + 点击点走自动点击截图
            for (var i = 0; i < args.Length; i++)
            {
                var name = args[i].ToLowerInvariant().TrimStart('-');
                if (name == "scroll" && i + 1 < args.Length && TryParseRect(args[i + 1], out var rect))
                {
                    ScrollCapture.Start(rect);
                    return;
                }

                if (name == "autoshot" && i + 1 < args.Length && TryParseRect(args[i + 1], out var shotRect))
                {
                    Dispatcher.BeginInvoke(new Action(() => StartAutoShot(shotRect)),
                        System.Windows.Threading.DispatcherPriority.Background);
                    return;
                }

                if (name == "clickshot" && i + 1 < args.Length)
                {
                    // 6 段（带点击点）直接开拍；4 段则等用户按滚轮选点击点，方便手工验证
                    if (TryParseRectAndPoint(args[i + 1], out var clickRect, out var clickPt))
                    {
                        Dispatcher.BeginInvoke(new Action(() => StartClickShot(clickRect, clickPt)),
                            System.Windows.Threading.DispatcherPriority.Background);
                        return;
                    }

                    if (TryParseRect(args[i + 1], out var pickRect))
                    {
                        Dispatcher.BeginInvoke(new Action(() => StartClickShot(pickRect, null)),
                            System.Windows.Threading.DispatcherPriority.Background);
                        return;
                    }
                }

                // 自动化验证用：--paste <图片> 以「待确认贴图」出来（滚轮/右键/中键 手工核对用）
                if (name == "paste" && i + 1 < args.Length && System.IO.File.Exists(args[i + 1]))
                {
                    var pastePath = args[i + 1];
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            var image = ScreenCapture.FromFile(pastePath);
                            PinImage(image, 120, 120, pending: true);
                            Log.Write("pasteui: shown " + pastePath);
                        }
                        catch (Exception ex)
                        {
                            Log.Write("pasteui failed: " + ex.Message);
                        }
                    }), System.Windows.Threading.DispatcherPriority.Background);
                    return;
                }

                // 自动化验证用：--pasteconfirm <图片> 把透明度调到 60% 再「中键落定」，核对复制与透明度
                if (name == "pasteconfirm" && i + 1 < args.Length && System.IO.File.Exists(args[i + 1]))
                {
                    var confirmPath = args[i + 1];
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            var image = ScreenCapture.FromFile(confirmPath);
                            var win = new PinnedWindow(image, 120, 120, 1.0, true);
                            win.Show();
                            win.TestPendingConfirm(0.60);
                            Log.Write("pasteconfirm: opacity=60% done");
                        }
                        catch (Exception ex)
                        {
                            Log.Write("pasteconfirm failed: " + ex.Message);
                        }

                        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2500) };
                        timer.Tick += (s, e) =>
                        {
                            timer.Stop();
                            Shutdown();
                        };
                        timer.Start();
                    }), System.Windows.Threading.DispatcherPriority.Background);
                    return;
                }

                // 自动化验证用：--traymenu x,y 把托盘菜单显示在指定位置，方便截图核对两个开关的勾选状态
                if (name == "traymenu" && i + 1 < args.Length && TryParseRect(args[i + 1], out var menuRect))
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                        _tray?.ShowMenuAt(new System.Drawing.Point(menuRect.X, menuRect.Y))),
                        System.Windows.Threading.DispatcherPriority.Background);
                    return;
                }

                // 自动化验证用：--copytest <图片> 擦一个洞后复制到剪贴板，核对 PNG（保透明）格式
                if (name == "copytest" && i + 1 < args.Length && System.IO.File.Exists(args[i + 1]))
                {
                    var copyPath = args[i + 1];
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            var image = ScreenCapture.FromFile(copyPath);
                            var win = new PinnedWindow(image, 80, 80);
                            win.Show();
                            win.RunCopyTest();
                        }
                        catch (Exception ex)
                        {
                            Log.Write("copytest failed: " + ex.Message);
                        }

                        Shutdown();
                    }), System.Windows.Threading.DispatcherPriority.Background);
                    return;
                }

                // 自动化验证用：--anno <图片> 直接把图贴出来并进批注态（截图核工具条/笔头光圈用）
                if (name == "anno" && i + 1 < args.Length && System.IO.File.Exists(args[i + 1]))
                {
                    var annoPath = args[i + 1];
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            var image = ScreenCapture.FromFile(annoPath);
                            var win = new PinnedWindow(image, 120, 120);
                            win.Show();
                            win.SelectToolForTest(AnnoTool.BgErase);
                            Log.Write("annoui: shown " + annoPath);
                        }
                        catch (Exception ex)
                        {
                            Log.Write("annoui failed: " + ex.Message);
                        }
                    }), System.Windows.Threading.DispatcherPriority.Background);
                    return;
                }

                // 自动化验证用：--bgtest <图片> <"x1,y1;x2,y2;..."> <输出目录>
                // 在批注态用「背景擦」沿折线擦一遍，输出擦过/撤销后两张 PNG，并核对透明像素数量
                if (name == "bgtest" && i + 2 < args.Length)
                {
                    var imgPath = args[i + 1];
                    var poly = args[i + 2];
                    var outDir = i + 3 < args.Length ? args[i + 3] : System.IO.Path.GetTempPath();
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            var pts = new List<System.Windows.Point>();
                            foreach (var pair in poly.Split(';'))
                            {
                                var xy = pair.Split(',');
                                pts.Add(new System.Windows.Point(double.Parse(xy[0]), double.Parse(xy[1])));
                            }

                            var image = ScreenCapture.FromFile(imgPath);
                            var win = new PinnedWindow(image, 60, 60);
                            win.Show();
                            win.RunBgEraseTest(System.IO.Path.Combine(outDir, "bgerase-擦过.png"),
                                System.IO.Path.Combine(outDir, "bgerase-撤销后.png"), pts.ToArray(), 46);
                            Log.Write("bgtest done");
                        }
                        catch (Exception ex)
                        {
                            Log.Write("bgtest failed: " + ex.Message);
                        }

                        Shutdown();
                    }), System.Windows.Threading.DispatcherPriority.Background);
                    return;
                }

                // 自动化验证用：--topdf <文件夹> 把该文件夹里的图片合成 PDF（与设置窗口按钮同一套逻辑）
                if (name == "topdf" && i + 1 < args.Length)
                {
                    var folder = args[i + 1];
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            var pdf = ImagePdf.Build(folder);
                            Log.Write("topdf: " + pdf.Path + " pages=" + pdf.Pages + " bytes=" + pdf.Bytes);
                            Toast.Show("图片已合成 PDF：" + pdf.Pages + " 页\n" + pdf.Path);
                        }
                        catch (Exception ex)
                        {
                            Log.Write("topdf failed: " + ex.Message);
                            Toast.Show("生成 PDF 失败：" + ex.Message);
                        }

                        Shutdown();
                    }), System.Windows.Threading.DispatcherPriority.Background);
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

        /// <summary>解析 "x,y,w,h,cx,cy"：前 4 个是区域，最后 2 个是点击点。</summary>
        private static bool TryParseRectAndPoint(string text, out System.Drawing.Rectangle rect,
            out System.Drawing.Point point)
        {
            rect = System.Drawing.Rectangle.Empty;
            point = System.Drawing.Point.Empty;

            var parts = (text ?? string.Empty).Split(',');
            if (parts.Length != 6)
                return false;

            int x, y, w, h, cx, cy;
            if (!int.TryParse(parts[0], out x) || !int.TryParse(parts[1], out y)
                || !int.TryParse(parts[2], out w) || !int.TryParse(parts[3], out h)
                || !int.TryParse(parts[4], out cx) || !int.TryParse(parts[5], out cy))
                return false;

            rect = new System.Drawing.Rectangle(x, y, Math.Max(40, w), Math.Max(40, h));
            point = new System.Drawing.Point(cx, cy);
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

            // 贴图先出「待确认」：滚轮调透明度、右键选百分比，中键或「确认贴图」才落定（同时复制到剪贴板）
            PinImage(image, cursor.X + offset, cursor.Y + offset, pending: true);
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

            if (outcome.PaddleMissingPlugin)
            {
                var dlg = new PaddleMissingWindow(ShowHotkeySettings);
                dlg.ShowDialog();
            }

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

        private void PinImage(System.Windows.Media.Imaging.BitmapSource image, double physicalX, double physicalY,
            bool pending = false)
        {
            var window = new PinnedWindow(image, physicalX, physicalY, 1.0, pending);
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
        /// 定时自动截图：以“这张贴图覆盖的屏幕区域”为基准连拍，区域不再固定全屏，全程不动鼠标。
        /// 入口在贴图右键菜单，目录/间隔/张数取自设置。
        /// </summary>
        internal void StartAutoShot(System.Drawing.Rectangle region)
        {
            AutoShotSession.StartTimed(region, _settings);
        }

        /// <summary>
        /// 自动点击截图：区域 = 这张贴图覆盖的屏幕矩形；点击点 = 用户按一下滚轮指定的那一点
        /// （可以落在区域之外，比如旁边的「刷新」「下一页」按钮）。点一下、等画面更新、再拍一张，共 N 次。
        /// </summary>
        internal void StartClickShot(System.Drawing.Rectangle region, System.Drawing.Point? clickPoint)
        {
            AutoShotSession.StartClick(region, clickPoint, _settings);
        }

        /// <summary>供 PinnedWindow 的右键菜单调用（不需要拿到 App 实例）。</summary>
        internal static void StartAutoShotAt(System.Drawing.Rectangle region)
        {
            if (Current is App app)
                app.StartAutoShot(region);
        }

        internal static void StartClickShotAt(System.Drawing.Rectangle region)
        {
            if (Current is App app)
                app.StartClickShot(region, null);
        }

        internal static void StartClickShotAt(System.Drawing.Rectangle region, System.Drawing.Point clickPoint)
        {
            if (Current is App app)
                app.StartClickShot(region, clickPoint);
        }
        private void ShowAbout()
        {
            PinnedWindow.ShowAboutWindow();
        }

        private void ExitApp()
        {
            AutoShotSession.StopAll();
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





