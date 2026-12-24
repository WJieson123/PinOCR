using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;

namespace PinOCR
{
    /// <summary>应用图标：统一取 exe 里嵌入的图标（assets\app.ico），无需外部文件。</summary>
    internal static class AppIcon
    {
        private static ImageSource _source;
        private static bool _loaded;

        public static ImageSource Source
        {
            get
            {
                if (!_loaded)
                {
                    _loaded = true;
                    _source = Load();
                }
                return _source;
            }
        }

        private static ImageSource Load()
        {
            try
            {
                var path = Environment.ProcessPath;
                if (string.IsNullOrEmpty(path))
                    return null;

                using (var icon = Drawing.Icon.ExtractAssociatedIcon(path))
                {
                    if (icon == null)
                        return null;

                    var source = Imaging.CreateBitmapSourceFromHIcon(
                        icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    source.Freeze();
                    return source;
                }
            }
            catch
            {
                return null;
            }
        }

        /// <summary>给窗口挂图标；窗口已自带图标时不覆盖。</summary>
        public static void Apply(Window window)
        {
            if (window == null || window.Icon != null)
                return;

            var source = Source;
            if (source != null)
                window.Icon = source;
        }
    }
}
