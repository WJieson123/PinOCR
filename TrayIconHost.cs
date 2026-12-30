using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PinOCR
{
    /// <summary>托盘图标：优先用 exe 内嵌的应用图标（assets\app.ico），取不到时退回运行时画的【字】徽标。</summary>
    internal sealed class TrayIconHost : IDisposable
    {
        private readonly NotifyIcon _notifyIcon;
        private readonly ToolStripMenuItem _snipItem;
        private readonly ToolStripMenuItem _pasteItem;
        private readonly ToolStripMenuItem _ocrItem;
        private readonly ToolStripMenuItem _autoPinItem;
        private readonly ToolStripMenuItem _newbieItem;
        private readonly Action _toggleAutoPin;
        private readonly Action _toggleNewbie;

        public TrayIconHost(Action snip, Action paste, Action ocrClipboard, Action settingsAction, Action help, Action about, Action exit, Settings current,
            Action toggleAutoPin = null, Action toggleNewbie = null)
        {
            var font = new Font("Microsoft YaHei UI", 9F);
            _toggleAutoPin = toggleAutoPin;
            _toggleNewbie = toggleNewbie;

            // ShowCheckMargin 必须开：ContextMenuStrip 默认是 false，而这里又把左侧图标栏 ShowImageMargin 关了，
            // 两个都为 false 时下面两个开关的勾选没有任何绘制位置 —— 勾上/没勾上看起来一模一样。
            var menu = new ContextMenuStrip { Font = font, ShowImageMargin = false, ShowCheckMargin = true };
            _snipItem = new ToolStripMenuItem("截图并贴图    " + current.Snip.Text, null, (s, e) => snip());
            _pasteItem = new ToolStripMenuItem("贴图：用剪贴板图片    " + current.Paste.Text, null, (s, e) => paste());
            _ocrItem = new ToolStripMenuItem("识别剪贴板图片文字    " + current.Ocr.Text, null, (s, e) => ocrClipboard());
            menu.Items.Add(_snipItem);
            menu.Items.Add(_pasteItem);
            menu.Items.Add(_ocrItem);
            menu.Items.Add(new ToolStripSeparator());

            // 两个开关直接放托盘上，随手一切就生效，不用进设置窗口
            // 除了左侧勾选框，文字后面还挂一个「已开 / 已关」：不同 Windows 主题下勾选框的样式差异很大
            // （有的只有一条细线），靠文字把状态再说一遍，一眼就能分辨。
            _autoPinItem = new ToolStripMenuItem(ToggleText(AutoPinLabel, current.AutoPinAfterSnip), null, (s, e) => _toggleAutoPin?.Invoke())
            {
                CheckOnClick = false,
                Checked = current.AutoPinAfterSnip,
                ToolTipText = "已开 = 截图后直接贴到屏幕上；已关 = 截图只复制到剪贴板，方便直接粘到别的软件"
            };
            _newbieItem = new ToolStripMenuItem(ToggleText(NewbieLabel, current.NewbieTips), null, (s, e) => _toggleNewbie?.Invoke())
            {
                CheckOnClick = false,
                Checked = current.NewbieTips,
                ToolTipText = "已开 = 贴图、批注时显示操作提示；已关 = 提示都不再弹，界面更干净"
            };
            menu.Items.Add(_autoPinItem);
            menu.Items.Add(_newbieItem);

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("快捷键设置…", null, (s, e) => settingsAction()));
            menu.Items.Add(new ToolStripMenuItem("使用说明", null, (s, e) => help()));
            menu.Items.Add(new ToolStripMenuItem("关于…　　　　v" + AboutInfo.Version, null, (s, e) => about()));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("退出贴图识字", null, (s, e) => exit()));

            _notifyIcon = new NotifyIcon
            {
                Icon = CreateIcon(),
                Text = AboutInfo.ProductName + " · " + AboutInfo.Tagline,
                Visible = true,
                ContextMenuStrip = menu
            };

            _notifyIcon.DoubleClick += (s, e) => snip();
        }

        /// <summary>热键改了以后刷新托盘菜单上显示的组合。</summary>
        public void SetShortcuts(string snipShortcut, string pasteShortcut, string ocrShortcut)
        {
            if (_snipItem != null)
                _snipItem.Text = "截图并贴图    " + snipShortcut;
            if (_pasteItem != null)
                _pasteItem.Text = "贴图：用剪贴板图片    " + pasteShortcut;
            if (_ocrItem != null)
                _ocrItem.Text = "识别剪贴板图片文字    " + ocrShortcut;
        }

        private const string AutoPinLabel = "截图后直接贴到屏幕";
        private const string NewbieLabel = "新手模式（显示操作提示）";

        /// <summary>开关项文字：名字 + 空格补到同一列 + 「已开 / 已关」，让两行的状态右对齐、好扫读。</summary>
        private static string ToggleText(string label, bool on)
        {
            const int column = 14; // 按全角字符数对齐
            var pad = new string('　', Math.Max(1, column - label.Length));
            return label + pad + (on ? "已开" : "已关");
        }

        /// <summary>两个开关的值变了（托盘点、设置窗口改）以后同步勾选状态。</summary>
        public void SetFlags(bool autoPinAfterSnip, bool newbieTips)
        {
            if (_autoPinItem != null)
            {
                _autoPinItem.Checked = autoPinAfterSnip;
                _autoPinItem.Text = ToggleText(AutoPinLabel, autoPinAfterSnip);
            }

            if (_newbieItem != null)
            {
                _newbieItem.Checked = newbieTips;
                _newbieItem.Text = ToggleText(NewbieLabel, newbieTips);
            }
        }

        /// <summary>仅测试用：把托盘菜单显示在屏幕指定位置，方便截图核对勾选状态。</summary>
        internal void ShowMenuAt(System.Drawing.Point location)
        {
            var menu = _notifyIcon == null ? null : _notifyIcon.ContextMenuStrip;
            if (menu != null)
                menu.Show(location);
        }

        private static Icon CreateIcon()
        {
            // 托盘取小尺寸（16/20/24/32）最清晰，ExtractAssociatedIcon 会按系统 DPI 挑最合适的一档
            try
            {
                var path = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(path))
                {
                    var appIcon = Icon.ExtractAssociatedIcon(path);
                    if (appIcon != null)
                        return appIcon;
                }
            }
            catch
            {
                // 取不到就退回手绘徽标
            }

            using (var bitmap = new Bitmap(32, 32))
            {
                using (var graphics = Graphics.FromImage(bitmap))
                {
                    graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    graphics.Clear(Color.Transparent);

                    using (var brush = new SolidBrush(Color.FromArgb(59, 158, 255)))
                        graphics.FillEllipse(brush, 1, 1, 30, 30);

                    using (var font = new Font("Microsoft YaHei UI", 16F, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var textBrush = new SolidBrush(Color.White))
                    {
                        var text = "字";
                        var size = graphics.MeasureString(text, font);
                        graphics.DrawString(text, font, textBrush, (32 - size.Width) / 2f, (32 - size.Height) / 2f + 1);
                    }
                }

                var handle = bitmap.GetHicon();
                try
                {
                    return (Icon)Icon.FromHandle(handle).Clone();
                }
                finally
                {
                    Native.DeleteObject(handle);
                }
            }
        }

        public void ShowBalloon(string title, string text)
        {
            _notifyIcon.BalloonTipTitle = title;
            _notifyIcon.BalloonTipText = text;
            _notifyIcon.ShowBalloonTip(3000);
        }

        public void Dispose()
        {
            if (_notifyIcon == null)
                return;

            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
        }
    }
}




