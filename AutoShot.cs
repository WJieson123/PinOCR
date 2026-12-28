using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Brush = System.Windows.Media.Brush;
using WBrush = System.Windows.Media.Brushes;
using WFontFamily = System.Windows.Media.FontFamily;
using Color = System.Windows.Media.Color;

namespace PinOCR
{
    /// <summary>
    /// 定时自动截图：以“当前这张贴图的区域”为准，按设置的间隔连拍 N 张存成 PNG。
    /// 入口在贴图右键菜单（跟滚动截图一样），区域内画面怎么变都照拍，不受焦点影响。
    /// 右上角会浮一块很小的进度牌：已拍几张、存到哪儿、一个「停止」按钮。
    /// </summary>
    internal sealed class AutoShotSession
    {
        private readonly Rectangle _region;
        private readonly string _dir;
        private readonly int _intervalSeconds;
        private readonly int _total;
        private readonly DispatcherTimer _timer;
        private AutoShotBadgeWindow _badge;
        private int _shot;
        private bool _closed;

        private static AutoShotSession _current;

        internal static bool IsRunning => _current != null;

        /// <summary>开始连拍；已经有一个在跑就先停掉它。</summary>
        internal static void Start(Rectangle region, Settings settings)
        {
            if (region.Width < 20 || region.Height < 20)
            {
                Toast.Show("这块区域太小了，先截一张大一点的图再自动截图");
                return;
            }

            _current?.Stop(true, true);

            var session = new AutoShotSession(region, settings);
            if (!session.PrepareResolved(out var error))
            {
                Toast.Show(error);
                return;
            }

            _current = session;
            session.Begin();
        }

        /// <summary>程序退出时收尾。</summary>
        internal static void StopAll()
        {
            _current?.Stop(false, false);
        }

        private AutoShotSession(Rectangle region, Settings settings)
        {
            _region = region;
            _intervalSeconds = Math.Max(1, Math.Min(3600, settings.AutoShotIntervalSeconds));
            _total = Math.Max(1, Math.Min(999, settings.AutoShotCount));

            var dir = string.IsNullOrWhiteSpace(settings.AutoShotFolder)
                ? (Path.GetDirectoryName(Environment.ProcessPath) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures))
                : settings.AutoShotFolder.Trim();

            _dir = dir;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(_intervalSeconds) };
            _timer.Tick += (s, e) => Tick();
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
            _badge = new AutoShotBadgeWindow(this, _region, _total, _intervalSeconds, _dir);
            _badge.Show();

            _timer.Start();
            Tick();

            Log.Write("autoshot begin: " + _region + " every " + _intervalSeconds + "s x" + _total + " -> " + _dir);
        }

        private void Tick()
        {
            if (_closed)
                return;

            try
            {
                var image = ScreenCapture.Capture(_region);
                var name = "自动截图_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png";
                ScreenCapture.SavePng(image, Path.Combine(_dir, name));
            }
            catch (Exception ex)
            {
                Log.Write("autoshot failed: " + ex.Message);
                Stop(false, true, "自动截图失败：" + ex.Message);
                return;
            }

            _shot++;
            _badge?.SetProgress(_shot);

            if (_shot >= _total)
                Stop(false, true);
        }

        internal int Shot => _shot;

        internal int Total => _total;

        internal string Folder => _dir;

        internal void StopByUser() => Stop(true, true);

        private void Stop(bool byUser, bool notify, string customMessage = null)
        {
            if (_closed)
                return;

            _closed = true;
            _timer.Stop();
            _badge?.Close();
            _badge = null;

            if (ReferenceEquals(_current, this))
                _current = null;

            if (!notify)
                return;

            Toast.Show(customMessage ?? (byUser
                ? "自动截图已停止，已保存 " + _shot + " 张到 " + _dir
                : "自动截图完成：共 " + _shot + " 张，保存在 " + _dir));
        }
    }

    /// <summary>连拍时浮在选区边上的小进度牌：张数进度 + 保存位置 + 停止按钮。</summary>
    internal sealed class AutoShotBadgeWindow : Window
    {
        private static readonly Brush TextBrush = new SolidColorBrush(Color.FromRgb(0x1F, 0x23, 0x28));
        private static readonly Brush MutedBrush = new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80));
        private static readonly Brush AccentBrush = new SolidColorBrush(Color.FromRgb(0x3B, 0x9E, 0xFF));

        private readonly AutoShotSession _owner;
        private readonly TextBlock _progress;
        private readonly TextBlock _folder;

        private const double CardWidth = 236;

        public AutoShotBadgeWindow(AutoShotSession owner, Rectangle region, int total, int seconds, string dir)
        {
            _owner = owner;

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
            var dot = new System.Windows.Shapes.Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = AccentBrush,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            titleRow.Children.Add(dot);
            titleRow.Children.Add(new TextBlock
            {
                Text = "定时自动截图",
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextBrush
            });
            stack.Children.Add(titleRow);

            _progress = new TextBlock
            {
                Text = "已拍 0 / " + total + " · 每 " + seconds + " 秒一张",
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

            _folder = new TextBlock
            {
                Text = "存到 " + dir,
                FontSize = 11,
                Foreground = MutedBrush,
                Margin = new Thickness(0, 2, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = dir
            };
            stack.Children.Add(_folder);

            var stop = new Button
            {
                Content = "停止连拍",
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

            Height = 150;
            Top = region.Top / scale;
            var maxTop = monitor.Bottom / scale - Height - 4;
            if (Top > maxTop)
                Top = Math.Max(monitor.Top / scale + 4, maxTop);
        }

        internal void SetProgress(int shot)
        {
            if (_progress != null)
                _progress.Text = "已拍 " + shot + " / " + _owner.Total + " 张";
        }
    }
}

