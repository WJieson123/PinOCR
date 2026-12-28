using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PinOCR
{
    internal enum AnnoTool
    {
        Rect,
        Ellipse,
        RectFill,
        EllipseFill,
        Arrow,
        Pen,
        Highlight,
        Mosaic,
        Text,
        Eraser,
        /// <summary>背景擦：把抹过的像素擦成透明（alpha=0），擦完就是异形贴图。</summary>
        BgErase
    }

    /// <summary>线型：实线 / 虚线 / 点线 / 点划线。</summary>
    internal enum AnnoLineStyle
    {
        Solid,
        Dash,
        Dot,
        DashDot
    }

    /// <summary>箭头样式：单头 / 双头 / 无头（纯线）/ 细长头。</summary>
    internal enum AnnoArrowStyle
    {
        Single,
        Double,
        None,
        Thin
    }

    /// <summary>一笔/一个标注。所有坐标都用**原图像素**，所以窗口缩放后位置不会跑。</summary>
    internal sealed class AnnoShape
    {
        public AnnoTool Tool;
        public Color Color = Color.FromRgb(0xFF, 0x3B, 0x30);
        public double Thickness = 3.0;
        public AnnoLineStyle LineStyle = AnnoLineStyle.Solid;
        public AnnoArrowStyle ArrowStyle = AnnoArrowStyle.Single;
        public List<Point> Points = new List<Point>();
        public Rect Rect;
        public Point Start;
        public Point End;
        public string Text;
        public double FontSize = 22.0;
        public Point TextOrigin;
        public BitmapSource Mosaic;
        public int MosaicBlock = 8;

        public Rect Bounds()
        {
            switch (Tool)
            {
                case AnnoTool.Pen:
                case AnnoTool.Highlight:
                {
                    if (Points.Count == 0)
                        return Rect.Empty;

                    var minX = Points[0].X;
                    var minY = Points[0].Y;
                    var maxX = minX;
                    var maxY = minY;
                    foreach (var p in Points)
                    {
                        minX = Math.Min(minX, p.X);
                        minY = Math.Min(minY, p.Y);
                        maxX = Math.Max(maxX, p.X);
                        maxY = Math.Max(maxY, p.Y);
                    }

                    var pad = Math.Max(4.0, Thickness);
                    return new Rect(minX - pad, minY - pad, maxX - minX + pad * 2, maxY - minY + pad * 2);
                }

                case AnnoTool.Arrow:
                {
                    var pad = Math.Max(10.0, Thickness * 3);
                    var x = Math.Min(Start.X, End.X) - pad;
                    var y = Math.Min(Start.Y, End.Y) - pad;
                    return new Rect(x, y,
                        Math.Abs(Start.X - End.X) + pad * 2,
                        Math.Abs(Start.Y - End.Y) + pad * 2);
                }

                case AnnoTool.Text:
                    return new Rect(TextOrigin.X - 4, TextOrigin.Y - 4,
                        Math.Max(20, (Text?.Length ?? 1) * FontSize * 0.7), FontSize * 1.5);

                default:
                    return Rect;
            }
        }
    }

    internal static class AnnoRenderer
    {
        private static readonly Typeface UiFace =
            new Typeface(new FontFamily("Microsoft YaHei UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        /// <summary>把一个标注画成可复用的 Drawing（原图像素坐标）。</summary>
        public static DrawingGroup Build(AnnoShape shape)
        {
            var group = new DrawingGroup();
            using (var dc = group.Open())
            {
                var brush = new SolidColorBrush(shape.Color);
                brush.Freeze();

                switch (shape.Tool)
                {
                    case AnnoTool.Mosaic:
                        if (shape.Mosaic != null && shape.Rect.Width >= 1 && shape.Rect.Height >= 1)
                        {
                            RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.NearestNeighbor);
                            dc.DrawImage(shape.Mosaic, shape.Rect);
                        }
                        break;

                    case AnnoTool.Text:
                        if (!string.IsNullOrEmpty(shape.Text))
                        {
                            var formatted = new FormattedText(
                                shape.Text,
                                CultureInfo.CurrentUICulture,
                                FlowDirection.LeftToRight,
                                UiFace,
                                shape.FontSize,
                                brush,
                                1.0);
                            dc.DrawText(formatted, shape.TextOrigin);
                        }
                        break;

                    case AnnoTool.Pen:
                    case AnnoTool.Highlight:
                        if (shape.Points.Count >= 1)
                        {
                            var pen = MakePen(brush, shape.Thickness, shape.LineStyle);
                            dc.DrawGeometry(null, pen, PathGeometry(shape.Points, shape.Points.Count == 1));
                        }
                        break;

                    case AnnoTool.Rect:
                    {
                        var pen = MakePen(brush, shape.Thickness, shape.LineStyle, PenLineJoin.Miter);
                        dc.DrawRectangle(null, pen, shape.Rect);
                        break;
                    }

                    case AnnoTool.Ellipse:
                    {
                        var pen = MakePen(brush, shape.Thickness, shape.LineStyle);
                        dc.DrawEllipse(null, pen,
                            new Point(shape.Rect.X + shape.Rect.Width / 2, shape.Rect.Y + shape.Rect.Height / 2),
                            Math.Max(0.5, shape.Rect.Width / 2), Math.Max(0.5, shape.Rect.Height / 2));
                        break;
                    }

                    // 实心填充：矩形/椭圆都只填色，不描边（颜色里带的透明度直接生效）
                    case AnnoTool.RectFill:
                        if (shape.Rect.Width >= 0.5 && shape.Rect.Height >= 0.5)
                            dc.DrawRectangle(brush, null, shape.Rect);
                        break;

                    case AnnoTool.EllipseFill:
                        if (shape.Rect.Width >= 0.5 && shape.Rect.Height >= 0.5)
                            dc.DrawEllipse(brush, null,
                                new Point(shape.Rect.X + shape.Rect.Width / 2, shape.Rect.Y + shape.Rect.Height / 2),
                                Math.Max(0.5, shape.Rect.Width / 2), Math.Max(0.5, shape.Rect.Height / 2));
                        break;

                    case AnnoTool.Arrow:
                        DrawArrow(dc, brush, shape.Start, shape.End, shape.Thickness, shape.LineStyle, shape.ArrowStyle);
                        break;
                }
            }

            return group;
        }

        /// <summary>按线型造画笔（虚线节拍按线宽比例走，粗细变了看起来还是一致）。</summary>
        private static Pen MakePen(Brush brush, double thickness, AnnoLineStyle style,
            PenLineJoin join = PenLineJoin.Round)
        {
            var pen = new Pen(brush, thickness)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = join
            };

            switch (style)
            {
                case AnnoLineStyle.Dash:
                    pen.DashStyle = new DashStyle(new double[] { 4, 2.4 }, 0);
                    pen.DashCap = PenLineCap.Flat;
                    pen.StartLineCap = PenLineCap.Flat;
                    pen.EndLineCap = PenLineCap.Flat;
                    break;

                case AnnoLineStyle.Dot:
                    pen.DashStyle = new DashStyle(new double[] { 0.6, 2.2 }, 0);
                    pen.DashCap = PenLineCap.Round;
                    break;

                case AnnoLineStyle.DashDot:
                    pen.DashStyle = new DashStyle(new double[] { 4, 2, 0.6, 2 }, 0);
                    pen.DashCap = PenLineCap.Flat;
                    break;
            }

            pen.Freeze();
            return pen;
        }

        /// <summary>拖动过程中的临时预览（虚线框，或正在画的那一笔）。</summary>
        public static DrawingGroup BuildDraft(AnnoTool tool, Color color, double thickness, List<Point> points, Rect rect,
            AnnoLineStyle lineStyle = AnnoLineStyle.Solid, AnnoArrowStyle arrowStyle = AnnoArrowStyle.Single,
            Point? start = null, Point? end = null)
        {
            var group = new DrawingGroup();
            using (var dc = group.Open())
            {
                var brush = new SolidColorBrush(color);
                brush.Freeze();

                if (tool == AnnoTool.Mosaic)
                {
                    var fill = new SolidColorBrush(Color.FromArgb(0x66, 0x80, 0x80, 0x80));
                    fill.Freeze();
                    var pen = new Pen(brush, 1.5) { DashStyle = new DashStyle(new double[] { 3, 3 }, 0) };
                    pen.Freeze();
                    dc.DrawRectangle(fill, pen, rect);
                    return group;
                }

                if (points != null && points.Count >= 1 && (tool == AnnoTool.Pen || tool == AnnoTool.Highlight))
                {
                    var pen = MakePen(brush, thickness, lineStyle);
                    dc.DrawGeometry(null, pen, PathGeometry(points, points.Count == 1));
                    return group;
                }

                var shape = new AnnoShape
                {
                    Tool = tool,
                    Color = color,
                    Thickness = thickness,
                    LineStyle = lineStyle,
                    ArrowStyle = arrowStyle,
                    Rect = rect,
                    // 箭头预览必须用真实起止点，否则往左上方向拖时预览的箭头会指反
                    Start = start ?? new Point(rect.X, rect.Y),
                    End = end ?? new Point(rect.X + rect.Width, rect.Y + rect.Height)
                };

                dc.DrawDrawing(Build(shape));
            }

            return group;
        }

        private static void DrawArrow(DrawingContext dc, Brush brush, Point from, Point to, double thickness,
            AnnoLineStyle lineStyle = AnnoLineStyle.Solid, AnnoArrowStyle arrowStyle = AnnoArrowStyle.Single)
        {
            var dx = to.X - from.X;
            var dy = to.Y - from.Y;
            var length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 1)
                return;

            var thin = arrowStyle == AnnoArrowStyle.Thin;
            var head = Math.Min(Math.Max(thin ? 18.0 : 12.0, thickness * (thin ? 6.5 : 4.5)), length);
            var spread = thin ? Math.PI / 12 : Math.PI / 7;
            var angle = Math.Atan2(dy, dx);

            if (arrowStyle == AnnoArrowStyle.None)
            {
                var plain = MakePen(brush, thickness, lineStyle);
                dc.DrawLine(plain, from, to);
                return;
            }

            var bodyEnd = new Point(to.X - Math.Cos(angle) * head * 0.85, to.Y - Math.Sin(angle) * head * 0.85);
            var pen = MakePen(brush, thickness, lineStyle);
            dc.DrawLine(pen, from, bodyEnd);

            DrawHead(dc, brush, to, angle, head, spread);

            if (arrowStyle == AnnoArrowStyle.Double)
            {
                var backAngle = angle + Math.PI;
                var bodyStart = new Point(from.X - Math.Cos(backAngle) * head * 0.85,
                                          from.Y - Math.Sin(backAngle) * head * 0.85);
                var startPen = MakePen(brush, thickness, lineStyle);
                dc.DrawLine(startPen, bodyStart, to);
                DrawHead(dc, brush, from, backAngle, head, spread);
            }
        }

        /// <summary>在 tip 处画一个实心三角箭头，方向 angle。</summary>
        private static void DrawHead(DrawingContext dc, Brush brush, Point tip, double angle, double head, double spread)
        {
            var wing = head * 0.55;
            var left = new Point(tip.X - Math.Cos(angle - spread) * wing * 1.35,
                                 tip.Y - Math.Sin(angle - spread) * wing * 1.35);
            var right = new Point(tip.X - Math.Cos(angle + spread) * wing * 1.35,
                                  tip.Y - Math.Sin(angle + spread) * wing * 1.35);

            var headGeometry = new StreamGeometry();
            using (var ctx = headGeometry.Open())
            {
                ctx.BeginFigure(tip, true, true);
                ctx.LineTo(left, true, false);
                ctx.LineTo(right, true, false);
            }

            headGeometry.Freeze();
            dc.DrawGeometry(brush, null, headGeometry);
        }

        private static Geometry PathGeometry(List<Point> points, bool dot)
        {
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                if (dot)
                {
                    // 单击一笔：画一个极短线段（配合圆头就是圆点）
                    ctx.BeginFigure(points[0], false, false);
                    ctx.LineTo(new Point(points[0].X + 0.1, points[0].Y + 0.1), true, false);
                }
                else
                {
                    ctx.BeginFigure(points[0], false, false);
                    for (var i = 1; i < points.Count; i++)
                        ctx.LineTo(points[i], true, false);
                }
            }

            geometry.Freeze();
            return geometry;
        }

        /// <summary>把一块区域做成马赛克：先缩小到 1/block，再用最近邻放大回原尺寸。</summary>
        public static BitmapSource Pixelate(BitmapSource source, Rect rectInPixels, int block)
        {
            var x = (int)Math.Max(0, Math.Floor(rectInPixels.X));
            var y = (int)Math.Max(0, Math.Floor(rectInPixels.Y));
            var w = (int)Math.Min(source.PixelWidth - x, Math.Ceiling(rectInPixels.Width));
            var h = (int)Math.Min(source.PixelHeight - y, Math.Ceiling(rectInPixels.Height));

            if (w <= 0 || h <= 0)
                return null;

            var cropped = new CroppedBitmap(source, new Int32Rect(x, y, w, h));
            var smallW = Math.Max(1, w / Math.Max(2, block));
            var smallH = Math.Max(1, h / Math.Max(2, block));

            var small = new TransformedBitmap(cropped, new ScaleTransform(
                (double)smallW / w, (double)smallH / h));

            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.NearestNeighbor);
            using (var dc = visual.RenderOpen())
                dc.DrawImage(small, new Rect(0, 0, w, h));

            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            RenderOptions.SetBitmapScalingMode(rtb, BitmapScalingMode.NearestNeighbor);
            rtb.Render(visual);
            rtb.Freeze();
            return rtb;
        }
    }
}
