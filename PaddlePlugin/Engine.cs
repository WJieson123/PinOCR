using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using OpenCvSharp;
using Sdcb.PaddleInference;
using Sdcb.PaddleOCR;
using Sdcb.PaddleOCR.Models.Local;

namespace PaddlePlugin
{
    /// <summary>
    /// 外置 PaddleOCR V5 识别引擎。由主程序通过反射加载：约定本类有无参构造、
    /// <c>Recognize(byte[])</c> 方法，以及 <c>EngineTag</c> / <c>LastError</c> 属性。
    /// 推理器在首次识别时懒加载，整个进程内复用；识别调用加锁串行化。
    /// </summary>
    public class Engine
    {
        private readonly object _sync = new object();
        private PaddleOcrAll _all;
        private string _initError;

        public string EngineTag => "Paddle V5";
        public string LastError => _initError;

        public PaddleResult Recognize(byte[] pngBytes)
        {
            var result = new PaddleResult();

            if (!Ensure())
            {
                result.Failure = "PaddleOCR 初始化失败：" + _initError;
                return result;
            }

            var watch = Stopwatch.StartNew();
            try
            {
                using Mat src = Cv2.ImDecode(pngBytes, ImreadModes.Color);
                if (src.Empty())
                {
                    result.Failure = "PaddleOCR 无法解码这张图片";
                    return result;
                }

                PaddleOcrResult ocr;
                lock (_sync)
                {
                    ocr = _all.Run(src);
                }

                var regions = OrderByReadingOrder(ocr.Regions, src.Height);

                var sb = new StringBuilder();
                foreach (var region in regions)
                {
                    var text = (region.Text ?? string.Empty).Trim();
                    if (string.IsNullOrWhiteSpace(text))
                        continue;

                    var box = ToBox(region.Rect, src.Width, src.Height);
                    result.Lines.Add(new PaddleLine { Text = text, X = box.X, Y = box.Y, W = box.W, H = box.H });
                    sb.AppendLine(text);
                }

                result.Text = sb.ToString().TrimEnd();
                result.LineCount = result.Lines.Count;
            }
            catch (Exception ex)
            {
                result.Failure = ex.GetType().Name + "：" + ex.Message;
            }

            watch.Stop();
            result.ElapsedMs = watch.ElapsedMilliseconds;
            return result;
        }

        private bool Ensure()
        {
            if (_all != null) return true;
            if (_initError != null) return false;

            lock (_sync)
            {
                if (_all != null) return true;
                if (_initError != null) return false;

                try
                {
                    var model = LocalFullModels.ChineseV5;
                    _all = new PaddleOcrAll(model, PaddleDevice.Mkldnn())
                    {
                        AllowRotateDetection = true,
                        Enable180Classification = false,
                    };
                    return true;
                }
                catch (Exception ex)
                {
                    _initError = ex.Message;
                    return false;
                }
            }
        }

        /// <summary>按阅读顺序排序：先按行（中心 Y 接近的算同一行），行内再按 X。</summary>
        private static PaddleOcrResultRegion[] OrderByReadingOrder(PaddleOcrResultRegion[] regions, int imageHeight)
        {
            if (regions == null || regions.Length == 0)
                return Array.Empty<PaddleOcrResultRegion>();

            var lineTolerance = Math.Max(8, imageHeight / 24.0);
            return regions
                .Select(r => new { Region = r, CenterY = r.Rect.Center.Y, CenterX = r.Rect.Center.X })
                .OrderBy(x => x.CenterY)
                .ThenBy(x => x.CenterX)
                .GroupBy(x => x.CenterY, new ToleranceEquality(lineTolerance))
                .SelectMany(g => g.OrderBy(x => x.CenterX))
                .Select(x => x.Region)
                .ToArray();
        }

        /// <summary>旋转框转成原图上的轴对齐外框（像素坐标）。</summary>
        private static PaddleLine ToBox(RotatedRect rect, int imgW, int imgH)
        {
            var pts = rect.Points();
            float minX = pts.Min(p => p.X);
            float minY = pts.Min(p => p.Y);
            float maxX = pts.Max(p => p.X);
            float maxY = pts.Max(p => p.Y);

            minX = Math.Max(0, minX);
            minY = Math.Max(0, minY);
            maxX = Math.Min(imgW, maxX);
            maxY = Math.Min(imgH, maxY);

            return new PaddleLine
            {
                X = minX,
                Y = minY,
                W = Math.Max(1, maxX - minX),
                H = Math.Max(1, maxY - minY)
            };
        }

        private sealed class ToleranceEquality : IEqualityComparer<double>
        {
            private readonly double _tolerance;

            public ToleranceEquality(double tolerance) => _tolerance = tolerance;

            public bool Equals(double a, double b) => Math.Abs(a - b) <= _tolerance;
            public int GetHashCode(double value) => 0;
        }
    }

    /// <summary>识别结果 DTO（主程序按属性名反射读取）。</summary>
    public sealed class PaddleResult
    {
        public string EngineTag { get; set; } = "Paddle V5";
        public string Text { get; set; } = string.Empty;
        public int LineCount { get; set; }
        public long ElapsedMs { get; set; }
        public string Failure { get; set; }
        public List<PaddleLine> Lines { get; set; } = new List<PaddleLine>();
    }

    /// <summary>一行文字在原图上的外框（像素坐标）。</summary>
    public sealed class PaddleLine
    {
        public string Text { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double W { get; set; }
        public double H { get; set; }
    }
}
