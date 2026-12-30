using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;

namespace PinOCR
{
    /// <summary>
    /// 测试内嵌版：程序集里带了一份 Paddle 运行时 zip（manifest 资源）。
    /// 首次用到 Paddle 时解压到本地目录（LocalAppData），反射加载器再从该目录加载。
    /// 普通精简版程序集里没有这个资源，<see cref="ResolveFolder"/> 返回 null，走原有外置目录逻辑。
    /// </summary>
    internal static class EmbeddedPaddle
    {
        private static string _folder;
        private static bool _resolved;

        /// <summary>返回内嵌运行时解压后的目录；没有内嵌资源时返回 null。</summary>
        public static string ResolveFolder()
        {
            if (_resolved)
                return _folder;

            _resolved = true;
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                var resName = asm.GetManifestResourceNames()
                    .FirstOrDefault(n => n.EndsWith("paddle-payload.zip", StringComparison.OrdinalIgnoreCase));
                if (resName == null)
                    return null;

                var target = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "PinOCR", "PaddleOCR");

                // 已解压过就直接复用，不重复解 400 多 MB
                if (File.Exists(Path.Combine(target, "PaddlePlugin.dll")))
                {
                    _folder = target;
                    return _folder;
                }

                Directory.CreateDirectory(target);
                using (var stream = asm.GetManifestResourceStream(resName))
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    archive.ExtractToDirectory(target, overwriteFiles: true);
                }

                _folder = target;
                Log.Write("embedded paddle payload extracted: " + target);
            }
            catch (Exception ex)
            {
                Log.Write("embedded paddle extract failed: " + ex.Message);
                _folder = null;
            }

            return _folder;
        }
    }
}
