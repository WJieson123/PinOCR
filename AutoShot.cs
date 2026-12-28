using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using WBrush = System.Windows.Media.Brushes;
using WFontFamily = System.Windows.Media.FontFamily;
using Color = System.Windows.Media.Color;
using Point = System.Drawing.Point;

namespace PinOCR
{
    internal enum AutoShotMode
    {
        /// <summary>按间隔自己拍，不碰鼠标。</summary>
        Timed,

        /// <summary>在贴图上右键的那个点上代点一下，等画面更新后再拍。</summary>
        Click
    }

    /// <summary>
    /// 自动截图：都以“当前这张贴图覆盖的屏幕区域”为基准，区域多大就拍多大，不拍全屏。
    /// 两种模式：
    ///   · 定时：按设置的间隔连拍 N 张，全程不动鼠标；
    ///   · 点击：把右键贴图时的那个点当点击点，每次先点一下、等画面更新、再拍一张，共 N 次。
    /// 区域外侧会浮一块小进度牌：已拍几张、点击点在哪、存到哪儿，一个「停止」按钮。
    /// </summary>
    internal sealed class AutoShotSession
    {
        private readonly AutoShotMode _mode;
        private readonly Rectangle _region;
        private readonly string _dir;
        private readonly int _intervalMs;
        private readonly int _settleMs;
        private readonly int _total;
        private Point? _clickPoint;   // 点击点：可能是右键落点，也可能是等用户按滚轮选出来的点（可以落在区域外）
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private AutoShotBadgeWindow _badge;
        private int _shot;
        private int _clicked;
        private bool _finished;

        private static AutoShotSession _current;

        internal static bool IsRunning => _current != null;

        internal static void StartTimed(Rectangle region, Settings settings)
            => Start(AutoShotMode.Timed, region, null, settings);

        internal static void StartClick(Rectangle region, Point? clickPoint, Settings settings)
            => Start(AutoShotMode.Click, region, clickPoint, settings);

        private static void Start(AutoShotMode mode, Rectangle region, Point? clickPoint, Settings settings)
        {
            if (region.Width < 20 || region.Height < 20)
            {
                Toast.Show("这块区域太小了，先截一张大一点的图再用自动截图");
                return;
            }

            _current?.StopByUser();

            var session = new AutoShotSession(mode, region, clickPoint, settings);
            if (!session.PrepareResolved(out var error))
            {
                Toast.Show(error);
                return;
            }

            _current = session;
            session.Begin();
        }

        /// <summary>程序退出时收尾（不弹提示）。</summary>
        internal static void StopAll()
        {
            _current?.Finish(false, false);
        }

        private AutoShotSession(AutoShotMode mode, Rectangle region, Point? clickPoint, Settings settings)
        {
            _mode = mode;
            _region = region;
            _clickPoint = clickPoint;
            _intervalMs = Math.Max(1, Math.Min(3600, settings.AutoShotIntervalSeconds)) * 1000;

            if (mode == AutoShotMode.Click)
            {
                _settleMs = Math.Max(100, Math.Min(10000, settings.AutoClickSettleMs));
                _total = Math.Max(1, Math.Min(999, settings.AutoClickCount));
            }
            else
            {
                _settleMs = 0;
                _total = Math.Max(1, Math.Min(999, settings.AutoShotCount));
            }

            _dir = string.IsNullOrWhiteSpace(settings.AutoShotFolder)
                ? (Path.GetDirectoryName(Environment.ProcessPath) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures))
                : settings.AutoShotFolder.Trim();
        }

        private bool PrepareResolved(out string error)
        {
            error = null;
            try
            {
                Directory.CreateDirectory(_dir);
                return true;
            }
            catch (Exception ex)
            {
                error = "自动截图的保存文件夹不可用：" + ex.Message;
                return false;
            }
        }

        private void Begin()
        {
            _badge = new AutoShotBadgeWindow(this, _region, _total, _intervalMs / 1000, _mode, _clickPoint, _settleMs, _dir);
            _badge.Show();

            Log.Write("autoshot begin: mode=" + _mode + " region=" + _region
                      + (_clickPoint.HasValue ? " click=" + _clickPoint.Value.X + "," + _clickPoint.Value.Y : string.Empty)
                      + " step=" + (_mode == AutoShotMode.Click ? _settleMs + "ms settle" : _intervalMs + "ms interval")
                      + " x" + _total + " -> " + _dir);

            _ = RunAsync();
        }

        private async Task RunAsync()
        {
            var token = _cts.Token;
            var restoreCursor = _mode == AutoShotMode.Click ? Native.GetCursorPosition() : default;

            try
            {
                // 点击模式：还没定点击点时，先等用户「按一下滚轮」把要点的位置指定出来。
                // 这一步允许点在贴图区域之外——比如区域边上的「刷新」「下一页」按钮。
                if (_mode == AutoShotMode.Click && !_clickPoint.HasValue)
                {
                    _badge?.SetStatus("鼠标移到要点的位置（可以在区域外），按一下滚轮；按 Esc 取消");
                    var picked = await ClickPointPicker.PickAsync(token);

                    if (!picked.HasValue)
                    {
                        Finish(true, true, "自动点击截图已取消：没有选点击点\n下一步：在贴图上右键 →「自动点击截图」，鼠标停在要点的按钮上按一下滚轮");
                        return;
                    }

                    _clickPoint = picked.Value;
                    _badge?.SetClickPoint(picked.Value);
                    _badge?.SetStatus("点击点选好了，先拍一张，再开始点…");
                    Log.Write("autoshot clickpoint: " + picked.Value.X + "," + picked.Value.Y
                              + " region=" + _region);
                    await Task.Delay(250, token);
                }

                if (_mode == AutoShotMode.Click)
                {
                    // 点击模式：点击点通常是「下一页 / 刷新」，所以先拍一张"翻页前"的留底，
                    // 之后每点一次再拍一张 —— 点 N 次得到 N+1 张（第 1 张是点之前，第 2 张起是点之后）。
                    if (token.IsCancellationRequested)
                        return;

                    _badge?.SetStatus("翻页前先拍第 1 张…");
                    CaptureOne();
                    Log.Write("autoshot shot 1 (before any click) -> " + _shot);

                    for (var i = 1; i <= _total; i++)
                    {
                        if (token.IsCancellationRequested)
                            break;

                        Native.LeftClickAt(_clickPoint.Value.X, _clickPoint.Value.Y);
                        _clicked = i;
                        Log.Write("autoshot click " + i + "/" + _total + " at "
                                  + _clickPoint.Value.X + "," + _clickPoint.Value.Y);

                        _badge?.SetStatus("已点 " + i + " / " + _total + " 次，等画面更新…");
                        await Task.Delay(_settleMs, token);

                        if (token.IsCancellationRequested)
                            break;

                        CaptureOne();

                        if (i < _total && !token.IsCancellationRequested)
                            await Task.Delay(120, token);   // 拍完喘口气，紧接着点下一次
                    }
                }
                else
                {
                    for (var i = 1; i <= _total; i++)
                    {
                        if (token.IsCancellationRequested)
                            break;

                        if (i > 1)
                            await Task.Delay(_intervalMs, token);

                        if (token.IsCancellationRequested)
                            break;

                        CaptureOne();
                    }
                }
            }
            catch (TaskCanceledException)
            {
                // 用户点了「停止」，正常收尾
            }
            catch (Exception ex)
            {
                Log.Write("autoshot failed: " + ex.Message);
                Finish(false, true, "自动截图失败：" + ex.Message);
                return;
            }
            finally
            {
                if (_mode == AutoShotMode.Click)
                {
                    try { Native.SetCursorPos(restoreCursor.X, restoreCursor.Y); } catch { }
                }
            }

            Finish(false, true);
        }

        private void CaptureOne()
        {
            var image = ScreenCapture.Capture(_region);
            var prefix = _mode == AutoShotMode.Click ? "自动点击截图_" : "自动截图_";
            var name = prefix + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png";
            ScreenCapture.SavePng(image, Path.Combine(_dir, name));

            _shot++;
            _badge?.SetProgress(_shot, _clicked);
            Log.Write("autoshot shot " + _shot + " (clicks=" + _clicked + ")");
        }

        internal int Shot => _shot;
        internal int Total => _total;
        internal AutoShotMode Mode => _mode;
        internal Point? ClickPoint => _clickPoint;
        internal string Folder => _dir;
        internal int SettleMs => _settleMs;

        internal void StopByUser() => Finish(true, true);

        private void Finish(bool byUser, bool notify, string customMessage = null)
        {
            if (_finished)
                return;

            _finished = true;
            try { _cts.Cancel(); } catch { }
            _badge?.Close();
            _badge = null;

            if (ReferenceEquals(_current, this))
                _current = null;

            Log.Write("autoshot end: shots=" + _shot + " clicks=" + _clicked + " byUser=" + byUser);

            if (!notify)
                return;

            if (customMessage != null)
            {
                Toast.Show(customMessage);
                return;
            }

            if (_mode == AutoShotMode.Click)
            {
                Toast.Show((byUser ? "自动点击截图已停止：" : "自动点击截图完成：")
                           + "点了 " + _clicked + " 次、拍了 " + _shot + " 张（第 1 张是点击之前）\n保存在 " + _dir);
            }
            else
            {
                Toast.Show(byUser
                    ? "自动截图已停止，已保存 " + _shot + " 张到 " + _dir
                    : "自动截图完成：共 " + _shot + " 张，保存在 " + _dir);
            }
        }
    }

    /// <summary>连拍时浮在选区边上的小进度牌：张数进度、点击点、保存位置、停止按钮。</summary>
    internal sealed class AutoShotBadgeWindow : Window
    {
        private static readonly Brush TextBrush = new SolidColorBrush(Color.FromRgb(0x1F, 0x23, 0x28));
        private static readonly Brush MutedBrush = new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80));
        private static readonly Brush AccentBrush = new SolidColorBrush(Color.FromRgb(0x3B, 0x9E, 0xFF));

        private readonly AutoShotSession _owner;
        private readonly TextBlock _progress;
        private readonly TextBlock _status;
        private readonly TextBlock _clickLine;

        private const double CardWidth = 246;

        public AutoShotBadgeWindow(AutoShotSession owner, Rectangle region, int total, int intervalSeconds,
            AutoShotMode mode, Point? clickPoint, int settleMs, string dir)
        {
            _owner = owner;
            var isClick = mode == AutoShotMode.Click;

            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = WBrush.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            FontFamily = new WFontFamily("Microsoft YaHei UI, Segoe UI");
            SnapsToDevicePixels = true;
            UseLayoutRounding = true;

            var card = new Border
            {
                Background = WBrush.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xE4, 0xE9, 0xF1)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 10, 12, 10),
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    BlurRadius = 14,
                    ShadowDepth = 2,
                    Opacity = 0.18,
                    Color = Colors.Black
                }
            };

            var stack = new StackPanel();

            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            titleRow.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = AccentBrush,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            titleRow.Children.Add(new TextBlock
            {
                Text = isClick ? "自动点击截图" : "定时自动截图",
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextBrush
            });
            stack.Children.Add(titleRow);

            _progress = new TextBlock
            {
                Text = isClick ? "已点 0 / " + total + " 次 · 已拍 0 / " + (total + 1) + " 张" : "已拍 0 / " + total + " 张",
                FontSize = 11.5,
                Foreground = MutedBrush,
                Margin = new Thickness(0, 3, 0, 0),
                TextWrapping = TextWrapping.Wrap
            };
            stack.Children.Add(_progress);

            stack.Children.Add(new TextBlock
            {
                Text = "区域 " + region.Width + "×" + region.Height + " px",
                FontSize = 11,
                Foreground = MutedBrush,
                Margin = new Thickness(0, 2, 0, 0)
            });

            if (isClick)
            {
                _clickLine = new TextBlock
                {
                    Text = clickPoint.HasValue
                        ? ClickLineText(clickPoint.Value, settleMs)
                        : "还没选点击点：鼠标停在要点的位置，按一下滚轮",
                    FontSize = 11,
                    Foreground = MutedBrush,
                    Margin = new Thickness(0, 2, 0, 0),
                    TextWrapping = TextWrapping.Wrap
                };
                stack.Children.Add(_clickLine);
            }
            else
            {
                stack.Children.Add(new TextBlock
                {
                    Text = "每 " + intervalSeconds + " 秒一张",
                    FontSize = 11,
                    Foreground = MutedBrush,
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }

            var folder = new TextBlock
            {
                Text = "存到 " + dir,
                FontSize = 11,
                Foreground = MutedBrush,
                Margin = new Thickness(0, 2, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = dir
            };
            stack.Children.Add(folder);

            _status = new TextBlock
            {
                Text = string.Empty,
                FontSize = 11,
                Foreground = AccentBrush,
                Margin = new Thickness(0, 3, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed
            };
            stack.Children.Add(_status);

            var stop = new Button
            {
                Content = isClick ? "停止点击截图" : "停止连拍",
                Style = (Style)Application.Current.Resources["PlainButton"],
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 8, 0, 0)
            };
            stop.Click += (s, e) => _owner.StopByUser();
            stack.Children.Add(stop);

            card.Child = stack;
            Content = card;

            var scale = Native.GetScaleForPoint(region.Left + 1, region.Top + 1);
            if (scale <= 0)
                scale = 1.0;

            var monitor = Native.GetMonitorBounds(new Native.POINT { X = region.Left, Y = region.Top });

            Width = CardWidth;
            Left = (region.Right + 14) / scale;
            if ((region.Right + 14) + CardWidth * scale > monitor.Right)
                Left = (region.Left - 14) / scale - CardWidth;
            if (Left < monitor.Left / scale + 4)
                Left = monitor.Left / scale + 4;

            Height = isClick ? 186 : 160;
            Top = region.Top / scale;
            var maxTop = monitor.Bottom / scale - Height - 4;
            if (Top > maxTop)
                Top = Math.Max(monitor.Top / scale + 4, maxTop);
        }

        private static string ClickLineText(Point p, int settleMs)
            => "点击点 (" + p.X + ", " + p.Y + ") · 点后等 " + (settleMs / 1000.0).ToString("0.#") + " 秒";

        /// <summary>滚轮选完点击点后，把牌子上那一行换成真实坐标（点击点可以在截图区域之外）。</summary>
        internal void SetClickPoint(Point point)
        {
            if (_clickLine != null)
                _clickLine.Text = ClickLineText(point, _owner.SettleMs);
        }

        internal void SetProgress(int shot, int clicks)
        {
            if (_progress == null)
                return;

            _progress.Text = _owner.Mode == AutoShotMode.Click
                ? "已点 " + clicks + " / " + _owner.Total + " 次 · 已拍 " + shot + " / " + (OwnerShots) + " 张"
                : "已拍 " + shot + " / " + _owner.Total + " 张";

            if (_status != null)
                _status.Visibility = Visibility.Collapsed;
        }

        private int OwnerShots => _owner.Total + 1;

        internal void SetStatus(string text)
        {
            if (_status == null)
                return;

            _status.Text = text;
            _status.Visibility = Visibility.Visible;
        }
    }
}




