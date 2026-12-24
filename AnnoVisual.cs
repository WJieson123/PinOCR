using System.Windows;
using System.Windows.Media;

namespace PinOCR
{
    /// <summary>
    /// 批注显图层：直接把 DrawingGroup（坐标是**原图像素**）画到元素上，按元素实际尺寸缩放，并裁到图片边界内。
    /// 用 FrameworkElement 自己画，而不是 Image + DrawingImage —— 后者会拿"图元包围盒"当自然尺寸，
    /// 一旦画到图片边缘外，包围盒变大，整张已画内容会被缩小重排。
    /// </summary>
    internal sealed class AnnoVisual : FrameworkElement
    {
        private DrawingGroup _drawing;

        /// <summary>源图（原图）像素尺寸，用来把像素坐标换算成元素内的 DIP。</summary>
        public Size SourceSize { get; set; }

        public DrawingGroup Drawing
        {
            get => _drawing;
            set
            {
                _drawing = value;
                InvalidateVisual();
            }
        }

        public void Refresh() => InvalidateVisual();

        protected override void OnRender(DrawingContext dc)
        {
            var width = ActualWidth;
            var height = ActualHeight;
            if (width <= 0 || height <= 0)
                return;

            // 裁到图片边界：画到边缘外的部分不会撑大任何东西
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, width, height)));

            if (_drawing != null && SourceSize.Width > 0 && SourceSize.Height > 0)
            {
                dc.PushTransform(new ScaleTransform(width / SourceSize.Width, height / SourceSize.Height));
                dc.DrawDrawing(_drawing);
                dc.Pop();
            }

            dc.Pop();
        }
    }
}
