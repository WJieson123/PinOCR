using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PinOCR
{
    /// <summary>
    /// 剪贴板读写。文本走 Win32 OpenClipboard/SetClipboardData（WPF 的 Clipboard.SetText
    /// 在输入法、微信这类常驻剪贴板查看器存在时会阻塞好几秒甚至报错，实测如此）。
    /// </summary>
    internal static class ClipboardHelper
    {
        private const uint CF_UNICODETEXT = 13;
        private const uint GMEM_MOVEABLE = 0x0002;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool OpenClipboard(IntPtr owner);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool EmptyClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetClipboardData(uint format, IntPtr data);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool CloseClipboard();

        [DllImport("kernel32.dll")]
        private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GlobalLock(IntPtr handle);

        [DllImport("kernel32.dll")]
        private static extern bool GlobalUnlock(IntPtr handle);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GlobalFree(IntPtr handle);

        public static bool SetText(string text)
        {
            if (string.IsNullOrEmpty(text))
                return false;

            for (var attempt = 0; attempt < 20; attempt++)
            {
                if (!OpenClipboard(IntPtr.Zero))
                {
                    Thread.Sleep(25);
                    continue;
                }

                var handle = IntPtr.Zero;
                try
                {
                    if (!EmptyClipboard())
                        continue;

                    var bytes = (uint)((text.Length + 1) * 2);
                    handle = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)bytes);
                    if (handle == IntPtr.Zero)
                        continue;

                    var target = GlobalLock(handle);
                    if (target == IntPtr.Zero)
                        continue;

                    try
                    {
                        Marshal.Copy(text.ToCharArray(), 0, target, text.Length);
                        Marshal.WriteInt16(target, text.Length * 2, 0);
                    }
                    finally
                    {
                        GlobalUnlock(handle);
                    }

                    if (SetClipboardData(CF_UNICODETEXT, handle) == IntPtr.Zero)
                        continue;

                    // 数据交给系统后不能再自己释放
                    handle = IntPtr.Zero;
                    return true;
                }
                finally
                {
                    if (handle != IntPtr.Zero)
                        GlobalFree(handle);
                    CloseClipboard();
                }
            }

            return false;
        }

        // PNG 流要保持可读，放在静态字段里挂着，别让 GC 提前收掉
        private static MemoryStream _pngPayload;

        /// <summary>
        /// 放一张图到剪贴板。keepAlpha=true 时额外补一个 "PNG" 格式：
        /// 常规位图（DIB）没有透明通道，只有"背擦"擦出来的异形图 / 透明 PNG
        /// 需要靠这个 PNG 流才能把 alpha 带到别的软件里。
        /// </summary>
        public static bool SetImage(BitmapSource image, bool keepAlpha = false)
        {
            if (image == null)
                return false;

            var hasAlpha = keepAlpha && HasAlpha(image);

            for (var attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    // 一个 DataObject 里同时放"常规位图"和"PNG 流"：
                    // 只放位图（DIB）没有透明通道；分两次 Set 会整份替换剪贴板，最后只剩 PNG，
                    // 粘到只认位图的程序里就变成"没有图片"。所以必须一次性放进去。
                    var data = new DataObject();
                    data.SetImage(image);

                    if (hasAlpha)
                    {
                        try
                        {
                            var stream = new MemoryStream();
                            var encoder = new PngBitmapEncoder();
                            encoder.Frames.Add(BitmapFrame.Create(image));
                            encoder.Save(stream);
                            stream.Position = 0;
                            _pngPayload = stream;
                            data.SetData(PngFormat, stream);
                        }
                        catch
                        {
                            // PNG 那一路放不进去也不影响位图
                        }
                    }

                    Clipboard.SetDataObject(data, true);
                    return true;
                }
                catch
                {
                }

                Thread.Sleep(60);
            }

            return false;
        }

        private const string PngFormat = "PNG";

        private static bool HasAlpha(BitmapSource image)
        {
            try
            {
                if (image.Format == PixelFormats.Bgra32 || image.Format == PixelFormats.Pbgra32
                    || image.Format == PixelFormats.Rgba64 || image.Format == PixelFormats.Prgba64)
                {
                    var w = image.PixelWidth;
                    var h = image.PixelHeight;
                    var stride = w * 4;
                    var buffer = new byte[stride * h];
                    var probe = image.Format == PixelFormats.Bgra32 || image.Format == PixelFormats.Pbgra32
                        ? image
                        : new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
                    probe.CopyPixels(buffer, stride, 0);

                    for (var i = 3; i < buffer.Length; i += 4)
                    {
                        if (buffer[i] != 255)
                            return true;
                    }
                }
            }
            catch
            {
            }

            return false;
        }
    }
}

