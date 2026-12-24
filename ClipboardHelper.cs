using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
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

        public static bool SetImage(BitmapSource image)
        {
            if (image == null)
                return false;

            for (var attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    Clipboard.SetImage(image);
                    return true;
                }
                catch
                {
                }

                Thread.Sleep(60);
            }

            return false;
        }
    }
}
