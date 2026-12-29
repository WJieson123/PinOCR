using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PinOCR
{
    /// <summary>
    /// 贴图的「不透明度」两段式交互。
    ///
    /// ① 待确认贴图（贴图 F3 / 托盘「贴图：用剪贴板图片」出来的第一态，还没落定）：
    ///    · 滚轮只作用在这张图上 —— 调不透明度（10%~100%，一格 5%），读数写在图片外面的确认条上；
    ///    · 右键 = 快捷百分比（100/80/60/40/20），当前值打勾；
    ///    · 鼠标中键，或点确认条上的「确认贴图」= 落定：按当前透明度贴到屏幕上，并复制到剪贴板；
    ///    · Esc / 双击 /「取消」= 这张不贴，直接收掉（不动剪贴板）。
    ///
    /// ② 已经贴好的图想再调：右键 →「调整透明度（滚轮）」回到同样的确认条，
    ///    滚轮调、中键或「完成」收工，Esc / 右键 也收工（不改剪贴板、不高亮闪烁）。
    ///
    /// 落定以后就是普通贴图：滚轮回到缩放，右键菜单换回识别/批注那套。
    /// </summary>
    public partial class PinnedWindow
    {
        private const double OpacityStep = 0.05;
        private const double OpacityMin = 0.10;

        private bool _pending;                       // 待落定：中键 = 确认贴图 + 复制
        private bool _adjusting;                     // 已落定、正在调透明度：中键 = 完成
        private double _opacity = 1.0;               // 图片层的不透明度（只影响显示，复制/另存仍是原像素）

        /// <summary>滚轮现在该调不透明度吗（待确认 / 调整中）。</summary>
        private bool OpacityMode => _pending || _adjusting;

        /// <summary>当前显示透明度（0.10~1.00）。</summary>
        internal double ImageOpacity => _opacity;

        private int Percent => (int)Math.Round(_opacity * 100);

        /// <summary>进入待确认态：虚线框 + 图片外面的确认条，先按 100% 显示。</summary>
        private void EnterPending()
        {
            _pending = true;
            _adjusting = false;

            ShowOpacityBar(true);
            ApplyOpacity(1.0);
            Log.Write("pending on: " + _source.PixelWidth + "x" + _source.PixelHeight);
        }

        /// <summary>已贴好的图重新调透明度（右键 →「调整透明度（滚轮）」）。</summary>
        private void EnterAdjust()
        {
            if (_pending)
                return;

            if (_textMode)
                ExitTextMode();
            if (_annoMode)
                ExitAnnoMode();

            _adjusting = true;
            ShowOpacityBar(false);
            ApplyLayout();
            Log.Write("opacity adjust on: " + Percent + "%");
        }

        private void ExitAdjust()
        {
            if (!_adjusting)
                return;

            _adjusting = false;
            HideOpacityBar();
            ApplyLayout();
            Log.Write("opacity adjust off: " + Percent + "%");
        }

        /// <summary>确认条：待确认时给「确认贴图 / 取消」，调整中给「完成」（Esc/右键也能收）。</summary>
        private void ShowOpacityBar(bool asPending)
        {
            if (PendingBar == null)
                return;

            PendingBar.Visibility = Visibility.Visible;

            if (PendingFrame != null)
                PendingFrame.Visibility = Visibility.Visible;

            if (PendingOkButton != null)
                PendingOkButton.Content = asPending ? "确认贴图" : "完成";

            if (PendingCancelButton != null)
                PendingCancelButton.Visibility = asPending ? Visibility.Visible : Visibility.Collapsed;

            if (PendingHintText != null)
            {
                PendingHintText.Text = asPending
                    ? "滚轮调透明度 · 中键确定 · 右键选百分比"
                    : "滚轮调透明度 · 中键完成 · Esc / 右键 退出调整";
            }
        }

        private void HideOpacityBar()
        {
            if (PendingBar != null)
                PendingBar.Visibility = Visibility.Collapsed;
            if (PendingFrame != null)
                PendingFrame.Visibility = Visibility.Collapsed;
        }

        /// <summary>确认条的实测高度（DIP）：窗口靠它加高一行，图片本身尺寸不变。</summary>
        private double MeasurePendingHeight(double availableWidth)
        {
            if (PendingBar == null || PendingPanel == null)
                return 0;

            var width = Math.Max(120, availableWidth - 12);
            PendingPanel.Width = width;
            if (PendingHintText != null)
                PendingHintText.MaxWidth = Math.Max(60, width - 8);

            PendingBar.Measure(new Size(width + 12, double.PositiveInfinity));
            var height = PendingBar.DesiredSize.Height;
            return height > 0 ? height : 30;
        }

        /// <summary>滚轮一格 ±5%，夹在 10%~100%，当场刷新读数和画面。</summary>
        private void AdjustOpacity(int steps)
        {
            ApplyOpacity(Math.Round(_opacity + steps * OpacityStep, 2));
        }

        /// <summary>落到具体值：只改显示层，不碰源像素（复制/另存还是原图）。</summary>
        private void ApplyOpacity(double value)
        {
            _opacity = Math.Max(OpacityMin, Math.Min(1.0, value));

            if (ImageHost != null)
                ImageHost.Opacity = _opacity;

            if (PendingOpacityText != null)
                PendingOpacityText.Text = "透明 " + Percent + "%";
        }

        /// <summary>落定：按当前透明度留在屏幕上，同时复制到剪贴板，然后变回普通贴图。</summary>
        private void ConfirmPending()
        {
            if (!_pending)
                return;

            _pending = false;
            HideOpacityBar();
            ApplyLayout();
            PlayPinFlash();

            var copied = ClipboardHelper.SetImage(RenderComposite(), keepAlpha: true);
            var opacityText = "透明 " + Percent + "%";

            Toast.Show(copied
                    ? "已贴到屏幕（" + opacityText + "），并已复制到剪贴板"
                    : "已贴到屏幕（" + opacityText + "）；剪贴板被其他程序占用，这张没复制成功",
                _physLeft, _physTop);

            Log.Write("pending confirm: opacity=" + Percent + "% copied=" + copied);
        }

        /// <summary>取消：这张不贴，窗口直接收掉，不动剪贴板。</summary>
        private void CancelPending()
        {
            _pending = false;
            Log.Write("pending cancel");
            Close();
        }

        /// <summary>中键 /「完成」：待确认就落定，调整中就直接收工。</summary>
        private void AcceptOpacity()
        {
            if (_pending)
                ConfirmPending();
            else
                ExitAdjust();
        }

        /// <summary>自动化验证用：把透明度调到指定值再落定，日志里记下复制的成败。</summary>
        internal void TestPendingConfirm(double opacity)
        {
            ApplyOpacity(opacity);
            ConfirmPending();
        }

        // ---- 界面事件 ----

        private void PendingOk_Click(object sender, RoutedEventArgs e) => AcceptOpacity();

        private void PendingCancel_Click(object sender, RoutedEventArgs e) => CancelPending();

        /// <summary>确认条上的空白处不要触发拖动（按钮各自处理，轮不到这里）。</summary>
        private void PendingBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
        }

        /// <summary>待确认态的右键：只给透明度百分比和「确认 / 取消」，不掺识别、批注那些落定后才有的项。</summary>
        private void ShowPendingMenu()
        {
            var menu = new ContextMenu
            {
                PlacementTarget = this,
                Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint
            };

            var separatorStyle = TryFindResource("MenuSeparatorStyle") as Style;

            foreach (var percent in new[] { 100, 80, 60, 40, 20 })
            {
                var item = new MenuItem
                {
                    Header = "透明度 " + percent + "%",
                    IsCheckable = true,
                    IsChecked = Math.Abs(Percent - percent) < 1
                };

                var value = percent / 100.0;
                item.Click += (s, e) => ApplyOpacity(value);
                menu.Items.Add(item);
            }

            menu.Items.Add(separatorStyle == null ? new Separator() : new Separator { Style = separatorStyle });

            var ok = new MenuItem
            {
                Header = "确认贴图（同时复制到剪贴板）",
                InputGestureText = "中键",
                FontWeight = FontWeights.SemiBold
            };
            ok.Click += (s, e) => ConfirmPending();
            menu.Items.Add(ok);

            var cancel = new MenuItem { Header = "取消，不贴这张", InputGestureText = "Esc" };
            cancel.Click += (s, e) => CancelPending();
            menu.Items.Add(cancel);

            menu.IsOpen = true;
        }

        /// <summary>普通贴图的右键菜单：打开时在「调整透明度（滚轮）」后面显示现在多少。</summary>
        private void PinMenu_Opened(object sender, RoutedEventArgs e)
        {
            if (OpacityItem != null)
                OpacityItem.InputGestureText = "现在 " + Percent + "%";
        }

        private void OpacityAdjust_Click(object sender, RoutedEventArgs e) => EnterAdjust();
    }
}
