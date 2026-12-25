using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace PinOCR
{
    /// <summary>屏幕抓取与位图工具，坐标全部用物理像素。</summary>
    internal static class ScreenCapture
    {
        /// <summary>抓取指定物理矩形（虚拟屏幕坐标）。</summary>
        public static BitmapSource Capture(Rectangle physicalRect)
        {
            var width = Math.Max(1, physicalRect.Width);
            var height = Math.Max(1, physicalRect.Height);

            using (var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb))
            {
                using (var graphics = Graphics.FromImage(bitmap))
                {
                    graphics.CopyFromScreen(physicalRect.Left, physicalRect.Top, 0, 0,
                        new System.Drawing.Size(width, height), CopyPixelOperation.SourceCopy);
                }

                var handle = bitmap.GetHbitmap();
                try
                {
                    var source = Imaging.CreateBitmapSourceFromHBitmap(handle, IntPtr.Zero, Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                    source.Freeze();
                    return source;
                }
                finally
                {
                    Native.DeleteObject(handle);
                }
            }
        }

        public static BitmapSource Crop(BitmapSource source, Int32Rect rect)
        {
            rect = new Int32Rect(
                Math.Max(0, rect.X),
                Math.Max(0, rect.Y),
                Math.Min(rect.Width, source.PixelWidth - Math.Max(0, rect.X)),
                Math.Min(rect.Height, source.PixelHeight - Math.Max(0, rect.Y)));

            if (rect.Width <= 0 || rect.Height <= 0)
                return source;

            var cropped = new CroppedBitmap(source, rect);
            cropped.Freeze();
            return cropped;
        }

        public static BitmapSource FromFile(string path)
        {
            using (var stream = File.OpenRead(path))
            {
                var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var frame = decoder.Frames[0];
                frame.Freeze();
                return frame;
            }
        }

        /// <summary>存成 PNG（自动建目录）。</summary>
        public static void SavePng(BitmapSource image, string path)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var stream = File.Create(path))
                encoder.Save(stream);
        }

        /// <summary>把位图统一成 32 位 BGRA（无预乘），便于后续处理和写剪贴板。</summary>
        public static BitmapSource Normalize(BitmapSource source)
        {
            if (source.Format == System.Windows.Media.PixelFormats.Bgra32)
                return source;

            var converted = new FormatConvertedBitmap(source, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            converted.Freeze();
            return converted;
        }
    }
}
