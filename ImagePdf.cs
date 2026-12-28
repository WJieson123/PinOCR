using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;

namespace PinOCR
{
    /// <summary>
    /// 把一个文件夹里的图片按文件名顺序合成一个 PDF（一图一页，尺寸按 96 DPI 折算成 pt，
    /// 也就是打印 100% 时和屏幕上一样大）。输出放在同一文件夹，名字 all-年月日_时分秒.pdf，
    /// 用时间戳命名，所以反复点也不会覆盖上一份。
    ///
    /// 不依赖任何第三方 PDF 库：直接按 PDF 1.4 的语法写文件，图片用 JPEG 以 DCTDecode 内嵌，
    /// 这样单文件发布不会多出原生依赖，体积也不涨。
    /// </summary>
    internal sealed class PdfResult
    {
        internal string Path;
        internal int Pages;
        internal long Bytes;
    }

    internal static class ImagePdf
    {
        private static readonly string[] Extensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff" };

        /// <summary>把 folder 里的图片合成 PDF；没有图就抛异常。progress(第几张, 文件名) 可选。</summary>
        internal static PdfResult Build(string folder, Action<int, string> progress = null)
        {
            if (string.IsNullOrWhiteSpace(folder))
                throw new InvalidOperationException("没有指定文件夹");

            var dir = folder.Trim();
            if (!Directory.Exists(dir))
                throw new DirectoryNotFoundException("这个文件夹不存在：" + dir);

            var files = new List<string>();
            foreach (var path in Directory.GetFiles(dir))
            {
                var ext = Path.GetExtension(path);
                foreach (var allowed in Extensions)
                {
                    if (string.Equals(ext, allowed, StringComparison.OrdinalIgnoreCase))
                    {
                        files.Add(path);
                        break;
                    }
                }
            }

            files.Sort(StringComparer.OrdinalIgnoreCase);   // 文件名带时间戳，按名字排就是按时间排
            if (files.Count == 0)
                throw new InvalidOperationException("这个文件夹里没有图片（png / jpg / bmp / gif / tif）");

            var pages = new List<Page>();
            for (var i = 0; i < files.Count; i++)
            {
                progress?.Invoke(i + 1, Path.GetFileName(files[i]));
                pages.Add(LoadJpeg(files[i]));
            }

            var name = "all-" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".pdf";
            var target = Path.Combine(dir, name);
            var n = 1;
            while (File.Exists(target))                    // 同一秒点两次也不覆盖
            {
                target = Path.Combine(dir, "all-" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + "-" + n + ".pdf");
                n++;
            }

            WritePdf(target, pages);

            return new PdfResult
            {
                Path = target,
                Pages = pages.Count,
                Bytes = new FileInfo(target).Length
            };
        }

        private sealed class Page
        {
            internal byte[] Jpeg;
            internal int Width;
            internal int Height;
        }

        /// <summary>读图并转成 JPEG 字节（PDF 里用 DCTDecode 直接塞 JPEG 原始数据）。</summary>
        private static Page LoadJpeg(string path)
        {
            using (var img = Image.FromFile(path))
            {
                var width = img.Width;
                var height = img.Height;

                using (var bmp = new Bitmap(width, height, PixelFormat.Format24bppRgb))
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.White);
                        g.DrawImage(img, 0, 0, width, height);
                    }

                    using (var ms = new MemoryStream())
                    {
                        var codec = GetJpegCodec();
                        if (codec != null)
                        {
                            using (var ps = new EncoderParameters(1))
                            {
                                ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 92L);
                                bmp.Save(ms, codec, ps);
                            }
                        }
                        else
                        {
                            bmp.Save(ms, ImageFormat.Jpeg);
                        }

                        return new Page { Jpeg = ms.ToArray(), Width = width, Height = height };
                    }
                }
            }
        }

        private static ImageCodecInfo GetJpegCodec()
        {
            foreach (var codec in ImageCodecInfo.GetImageEncoders())
            {
                if (codec.FormatID == ImageFormat.Jpeg.Guid)
                    return codec;
            }

            return null;
        }

        private const double PtPerPixel = 72.0 / 96.0;   // 96 DPI 的屏幕像素折算成 PDF 的点

        private static void WritePdf(string target, List<Page> pages)
        {
            var offsets = new List<long>();

            using (var fs = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                WriteAscii(fs, "%PDF-1.4\n%\u00E2\u00E3\u00CF\u00D3\n");

                // 1 = 目录，2 = 页树；之后每张图占 3 个对象：页面、内容流、图像
                var kids = new StringBuilder();
                for (var i = 0; i < pages.Count; i++)
                    kids.Append(3 + i * 3).Append(" 0 R ");

                AddObject(fs, offsets, 1, "<< /Type /Catalog /Pages 2 0 R >>");
                AddObject(fs, offsets, 2,
                    "<< /Type /Pages /Kids [" + kids.ToString().TrimEnd() + "] /Count " + pages.Count + " >>");

                for (var i = 0; i < pages.Count; i++)
                {
                    var page = pages[i];
                    var pageNo = 3 + i * 3;
                    var contentNo = pageNo + 1;
                    var imageNo = pageNo + 2;

                    var w = (page.Width * PtPerPixel).ToString("0.####", CultureInfo.InvariantCulture);
                    var h = (page.Height * PtPerPixel).ToString("0.####", CultureInfo.InvariantCulture);

                    AddObject(fs, offsets, pageNo,
                        "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 " + w + " " + h + "]"
                        + " /Resources << /XObject << /Im0 " + imageNo + " 0 R >> >>"
                        + " /Contents " + contentNo + " 0 R >>");

                    var content = "q\n" + w + " 0 0 " + h + " 0 0 cm\n/Im0 Do\nQ\n";
                    var contentBytes = Encoding.ASCII.GetBytes(content);
                    AddStreamObject(fs, offsets, contentNo,
                        "<< /Length " + contentBytes.Length + " >>", contentBytes);

                    AddStreamObject(fs, offsets, imageNo,
                        "<< /Type /XObject /Subtype /Image /Width " + page.Width + " /Height " + page.Height
                        + " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length "
                        + page.Jpeg.Length + " >>", page.Jpeg);
                }

                var xrefPos = fs.Position;
                var total = offsets.Count + 1;
                WriteAscii(fs, "xref\n0 " + total + "\n0000000000 65535 f \n");
                foreach (var off in offsets)
                    WriteAscii(fs, off.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");

                WriteAscii(fs, "trailer\n<< /Size " + total + " /Root 1 0 R >>\nstartxref\n"
                               + xrefPos.ToString(CultureInfo.InvariantCulture) + "\n%%EOF\n");
            }
        }

        private static void AddObject(FileStream fs, List<long> offsets, int number, string body)
        {
            offsets.Add(fs.Position);
            WriteAscii(fs, number + " 0 obj\n" + body + "\nendobj\n");
        }

        private static void AddStreamObject(FileStream fs, List<long> offsets, int number, string dict, byte[] data)
        {
            offsets.Add(fs.Position);
            WriteAscii(fs, number + " 0 obj\n" + dict + "\nstream\n");
            fs.Write(data, 0, data.Length);
            WriteAscii(fs, "\nendstream\nendobj\n");
        }

        private static void WriteAscii(FileStream fs, string text)
        {
            var bytes = Encoding.ASCII.GetBytes(text);
            fs.Write(bytes, 0, bytes.Length);
        }
    }
}
