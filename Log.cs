using System;
using System.IO;

namespace PinOCR
{
    /// <summary>排障日志：只有设置了环境变量 PINOCR_LOG=1 时才写文件，平时零开销。</summary>
    internal static class Log
    {
        private static readonly bool Enabled =
            Environment.GetEnvironmentVariable("PINOCR_LOG") == "1";

        private static readonly string Path =
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pinocr.log");

        public static void Write(string message)
        {
            if (!Enabled)
                return;

            try
            {
                File.AppendAllText(Path, DateTime.Now.ToString("HH:mm:ss.fff") + "  " + message + Environment.NewLine);
            }
            catch
            {
            }
        }
    }
}
