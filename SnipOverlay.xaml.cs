using System;
using System.Drawing;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Point = System.Windows.Point;

namespace PinOCR
{
    /// <summary>整屏蒙层框选：显示冻结的屏幕截图，拖出矩形后返回该区域的物理像素坐标。</summary>
    public partial class SnipOverlay : Window
    {
        private readonly BitmapSource _shot;
        private readonly Rectangle _monitor;
        private readonly double _scale;

        private bool _dragging;
        private Point _start;

        private const double LoupeSize = 110;
        private const int LoupePatchPx = 21;

        public event Action<Int32Rect> Completed;

        public SnipOverlay(BitmapSource shot, Rectangle monitor, double scale, bool autoPin = true)
        {
            InitializeComponent();

            _shot = shot;
            _monitor = monitor;
            _scale = scale <= 0 ? 1.0 : scale;

            // 新手模式关掉后，顶部这条“拖动框选…”的提示也不显示，截屏时更干净
            if (!Tips.Enabled)
                HintBadge.Visibility = Visibility.Collapsed;
            else if (!autoPin)
                HintText.Text = "拖动鼠标框选要复制到剪贴板的区域 · 松开即复制 · Esc 或右键取消";

            ShotImage.Source = shot;
            Width = monitor.Width / _scale;
            Height = monitor.Height / _scale;

            Loaded += (s, e) => Place();
            Deactivated += (s, e) => { };
        }

        private void Place()
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero)
                return;

            Native.SetWindowPos(hwnd, IntPtr.Zero,
                _monitor.X, _monitor.Y, _monitor.Width, _monitor.Height,
                Native.SWP_NOZORDER | Native.SWP_SHOWWINDOW);

            Log.Write("overlay place: monitor=" + _monitor + " scale=" + _scale + " dip=" + Width + "x" + Height +
                      " shot=" + _shot.PixelWidth + "x" + _shot.PixelHeight);

            Activate();
            Focus();
            Native.SetForeground(hwnd);
            Keyboard.Focus(this);

            // 打开就把放大镜放到当前光标处，不用先挪一下鼠标
            var cur = Native.GetCursorPosition();
            UpdateLoupe(new Point((cur.X - _monitor.X) / _scale, (cur.Y - _monitor.Y) / _scale));

            Dispatcher.BeginInvoke(new Action(DimAll), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        /// <summary>未框选时整屏压暗，避免蒙层看起来"没生效"。</summary>
        private void DimAll()
        {
            var width = RootGrid.ActualWidth > 0 ? RootGrid.ActualWidth : Width;
            var height = RootGrid.ActualHeight > 0 ? RootGrid.ActualHeight : Height;

            SetRect(ShadeTop, 0, 0, width, height);
            SetRect(ShadeBottom, 0, 0, 0, 0);
            SetRect(ShadeLeft, 0, 0, 0, 0);
            SetRect(ShadeRight, 0, 0, 0, 0);

            SelBorder.Visibility = Visibility.Collapsed;
            SizeBadge.Visibility = Visibility.Collapsed;
        }

        /// <summary>跟随光标刷新放大镜：取光标周围 21×21 物理像素放大显示，十字线对准中心。</summary>
        private void UpdateLoupe(Point p)
        {
            if (_shot == null || _shot.PixelWidth <= 0 || _shot.PixelHeight <= 0)
            {
                Loupe.Visibility = Visibility.Collapsed;
                return;
            }

            var side = LoupePatchPx;
            if (side > _shot.PixelWidth || side > _shot.PixelHeight)
            {
                Loupe.Visibility = Visibility.Collapsed;
                return;
            }

            var x = (int)Math.Round(p.X * _scale - side / 2.0);
            var y = (int)Math.Round(p.Y * _scale - side / 2.0);
            x = Math.Max(0, Math.Min(x, _shot.PixelWidth - side));
            y = Math.Max(0, Math.Min(y, _shot.PixelHeight - side));

            LoupeImage.Source = ScreenCapture.Crop(_shot, new Int32Rect(x, y, side, side));

            var totalW = RootGrid.ActualWidth;
            var totalH = RootGrid.ActualHeight;

            // 默认放在光标右上方；靠近右/下边缘时翻到左/上方，避免放大镜被裁出屏幕
            double left = p.X + 18;
            double top = p.Y - LoupeSize - 18;
            if (left + LoupeSize > totalW - 4) left = p.X - LoupeSize - 18;
            if (top < 4) top = p.Y + 18;
            left = Math.Max(4, Math.Min(left, totalW - LoupeSize - 4));
            top = Math.Max(4, Math.Min(top, totalH - LoupeSize - 4));

            Loupe.Margin = new Thickness(left, top, 0, 0);
            Loupe.Visibility = Visibility.Visible;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);

            _dragging = true;
            _start = e.GetPosition(RootGrid);
            Log.Write("overlay mouse down at " + _start);
            CaptureMouse();
            UpdateSelection(_start, _start);
            UpdateLoupe(_start);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            var p = e.GetPosition(RootGrid);
            UpdateLoupe(p);

            if (_dragging)
                UpdateSelection(_start, p);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);

            Loupe.Visibility = Visibility.Collapsed;

            if (!_dragging)
                return;

            _dragging = false;
            ReleaseMouseCapture();

            var selection = Normalize(_start, e.GetPosition(RootGrid));
            Log.Write("overlay mouse up at " + e.GetPosition(RootGrid) + " selection=" + selection +
                      " scale=" + _scale + " monitor=" + _monitor);
            if (selection.Width < 4 || selection.Height < 4)
            {
                Close();
                return;
            }

            var physical = new Int32Rect(
                _monitor.X + (int)Math.Round(selection.X * _scale),
                _monitor.Y + (int)Math.Round(selection.Y * _scale),
                Math.Max(1, (int)Math.Round(selection.Width * _scale)),
                Math.Max(1, (int)Math.Round(selection.Height * _scale)));

            Close();
            Completed?.Invoke(physical);
        }

        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonUp(e);
            Loupe.Visibility = Visibility.Collapsed;
            Close();
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);

            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
        }

        private void UpdateSelection(Point a, Point b)
        {
            // 取整到设备像素，蓝框和白区边界才不会一个压线一个跨半像素
            var raw = Normalize(a, b);
            var rect = new Rect(Math.Round(raw.X), Math.Round(raw.Y),
                Math.Round(raw.Width), Math.Round(raw.Height));

            var totalWidth = RootGrid.ActualWidth;
            var totalHeight = RootGrid.ActualHeight;

            SelBorder.Visibility = Visibility.Visible;
            SelBorder.Margin = new Thickness(rect.X, rect.Y, 0, 0);
            SelBorder.Width = Math.Max(1, rect.Width);
            SelBorder.Height = Math.Max(1, rect.Height);

            SetRect(ShadeTop, 0, 0, totalWidth, rect.Y);
            SetRect(ShadeBottom, 0, rect.Bottom, totalWidth, Math.Max(0, totalHeight - rect.Bottom));
            SetRect(ShadeLeft, 0, rect.Y, rect.X, rect.Height);
            SetRect(ShadeRight, rect.Right, rect.Y, Math.Max(0, totalWidth - rect.Right), rect.Height);

            var physicalWidth = (int)Math.Round(rect.Width * _scale);
            var physicalHeight = (int)Math.Round(rect.Height * _scale);
            SizeText.Text = physicalWidth + " × " + physicalHeight;

            SizeBadge.Visibility = rect.Width > 8 && rect.Height > 8 ? Visibility.Visible : Visibility.Collapsed;

            var badgeWidth = SizeBadge.ActualWidth > 0 ? SizeBadge.ActualWidth : 80;
            var badgeLeft = rect.X;
            if (badgeLeft + badgeWidth > totalWidth - 4)
                badgeLeft = Math.Max(4, totalWidth - badgeWidth - 4);

            var badgeTop = rect.Y - 26;
            if (badgeTop < 4)
                badgeTop = rect.Y + 6;

            SizeBadge.Margin = new Thickness(badgeLeft, badgeTop, 0, 0);
        }

        private static void SetRect(System.Windows.Shapes.Rectangle rectangle, double x, double y, double width, double height)
        {
            System.Windows.Controls.Canvas.SetLeft(rectangle, x);
            System.Windows.Controls.Canvas.SetTop(rectangle, y);
            rectangle.Width = Math.Max(0, width);
            rectangle.Height = Math.Max(0, height);
        }

        private static Rect Normalize(Point a, Point b)
        {
            var x = Math.Min(a.X, b.X);
            var y = Math.Min(a.Y, b.Y);
            var width = Math.Abs(a.X - b.X);
            var height = Math.Abs(a.Y - b.Y);
            return new Rect(x, y, width, height);
        }
    }
}
