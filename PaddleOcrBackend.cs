using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;

namespace PinOCR
{
    /// <summary>
    /// 外置 PaddleOCR 插件加载器。主程序不编译期依赖 Sdcb/OpenCvSharp：
    /// 首次选择 Paddle 时，从外置目录（默认 exe 同级 `PaddleOCR\`，可在设置里指定）反射加载
    /// `PaddlePlugin.dll`，约定其中有一个含 `Recognize(byte[])` 方法的识别类。
    /// 目录缺失、插件加载或识别失败都写进 <see cref="OcrOutcome.Failure"/>，由上层回退 Windows OCR。
    /// </summary>
    internal static class PaddleOcrBackend
    {
        private static readonly object Sync = new object();
        private static Assembly _pluginAssembly;
        private static object _engine;
        private static string _loadError;
        private static string _sidecarDir;
        private static bool _resolveHooked;

        /// <summary>本次失败是否属于「外置插件根本没装/没找到」（区别于组件损坏、加载失败）。</summary>
        public static bool IsMissingPlugin { get; private set; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetDllDirectoryW(string lpPathName);

        public static OcrOutcome Recognize(BitmapSource source, byte[] pngBytes)
        {
            var outcome = new OcrOutcome
            {
                EngineTag = "Paddle V5",
                Image = source,
                Lines = new List<OcrLineBox>()
            };

            if (!TryLoad(out var error))
            {
                outcome.Failure = error;
                return outcome;
            }

            try
            {
                var method = _engine.GetType().GetMethod("Recognize");
                if (method == null)
                {
                    outcome.Failure = "Paddle 插件缺少 Recognize 方法";
                    return outcome;
                }

                var result = method.Invoke(_engine, new object[] { pngBytes });
                if (result == null)
                {
                    outcome.Failure = "Paddle 插件返回空结果";
                    return outcome;
                }

                outcome.EngineTag = ReadString(result, "EngineTag") ?? "Paddle V5";
                outcome.Text = OcrService.Tidy(ReadString(result, "Text") ?? string.Empty);
                outcome.LineCount = ReadInt(result, "LineCount");
                outcome.ElapsedMs = ReadLong(result, "ElapsedMs");
                outcome.Failure = ReadString(result, "Failure");
                outcome.Lines = ReadLines(result);
            }
            catch (Exception ex)
            {
                outcome.Failure = ex.GetType().Name + "：" + ex.Message;
                Log.Write("paddle plugin invoke failed: " + ex);
            }

            return outcome;
        }

        private static bool TryLoad(out string error)
        {
            lock (Sync)
            {
                if (_engine != null)
                {
                    error = null;
                    return true;
                }
                if (_loadError != null)
                {
                    error = _loadError;
                    return false;
                }

                _sidecarDir = ResolveSidecarDir();
                EnsureExtracted(_sidecarDir);
                var pluginDll = Path.Combine(_sidecarDir, "PaddlePlugin.dll");
                if (!File.Exists(pluginDll))
                {
                    IsMissingPlugin = true;
                    _loadError = "未找到外置 Paddle 组件（" + pluginDll + "）：把 PaddleOCR 文件夹放到程序同级目录，或在设置里指定它的位置；也可从 GitHub 下载插件包。";
                    Log.Write(_loadError);
                    error = _loadError;
                    return false;
                }
                IsMissingPlugin = false;

                try
                {
                    HookAssemblyResolve();
                    AddNativeSearchPath(_sidecarDir);

                    _pluginAssembly = Assembly.LoadFrom(pluginDll);
                    Type engineType = null;
                    foreach (var t in _pluginAssembly.GetTypes())
                    {
                        if (t.IsClass && !t.IsAbstract && t.GetMethod("Recognize") != null)
                        {
                            engineType = t;
                            break;
                        }
                    }
                    if (engineType == null)
                        throw new Exception("插件里没有可用的识别类（含 Recognize 方法）");

                    _engine = Activator.CreateInstance(engineType);
                    error = null;
                    return true;
                }
                catch (Exception ex)
                {
                    _loadError = "Paddle 插件加载失败：" + ex.GetType().Name + "：" + ex.Message;
                    Log.Write(_loadError);
                    error = _loadError;
                    return false;
                }
            }
        }

        private static string ResolveSidecarDir()
        {
            // 内嵌测试版：程序集里带运行时资源，优先解压到 LocalAppData 并从那里加载
            var embedded = EmbeddedPaddle.ResolveFolder();
            if (embedded != null)
                return embedded;

            var custom = OcrService.PaddleFolder;
            if (!string.IsNullOrWhiteSpace(custom) && Directory.Exists(custom))
                return Path.GetFullPath(custom);

            var exeDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppDomain.CurrentDomain.BaseDirectory;
            var defaultDir = Path.Combine(exeDir, "PaddleOCR");
            return string.IsNullOrWhiteSpace(custom) ? defaultDir : Path.GetFullPath(custom);
        }

        /// <summary>
        /// 目标目录里还没有插件 dll 时，找随包的 `PaddleOCR.zip` 就地解压；
        /// 解压目录之后再被反射加载。zip 不在就保持原样，交给上层回退 Windows OCR。
        /// </summary>
        private static void EnsureExtracted(string targetDir)
        {
            try
            {
                if (File.Exists(Path.Combine(targetDir, "PaddlePlugin.dll")))
                    return;

                var exeDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppDomain.CurrentDomain.BaseDirectory;
                var parentDir = Path.GetDirectoryName(targetDir) ?? targetDir;
                var candidates = new[]
                {
                    Path.Combine(exeDir, "PaddleOCR.zip"),
                    Path.Combine(parentDir, "PaddleOCR.zip")
                };

                var zip = Array.Find(candidates, File.Exists);
                if (zip == null)
                    return;

                Directory.CreateDirectory(targetDir);
                Log.Write("paddle plugin zip found: " + zip + ", extracting to " + targetDir);

                using (var archive = ZipFile.OpenRead(zip))
                {
                    archive.ExtractToDirectory(targetDir, overwriteFiles: true);
                }

                // 兼容旧包：压缩条目可能多套一层同名目录（PaddleOCR/xxx），把内层内容抬到目标目录
                var nested = Path.Combine(targetDir, "PaddleOCR");
                if (!File.Exists(Path.Combine(targetDir, "PaddlePlugin.dll")) && Directory.Exists(nested))
                {
                    foreach (var file in Directory.GetFiles(nested))
                        File.Move(file, Path.Combine(targetDir, Path.GetFileName(file)), overwrite: true);
                    foreach (var dir in Directory.GetDirectories(nested))
                        Directory.Move(dir, Path.Combine(targetDir, Path.GetFileName(dir)));
                    Directory.Delete(nested, true);
                }

                Log.Write("paddle plugin zip extracted: " + targetDir);
            }
            catch (Exception ex)
            {
                Log.Write("paddle zip extract failed: " + ex.Message);
            }
        }

        private static void HookAssemblyResolve()
        {
            if (_resolveHooked)
                return;
            _resolveHooked = true;

            AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
            {
                if (_sidecarDir == null)
                    return null;
                var simpleName = new AssemblyName(args.Name).Name + ".dll";
                var path = Path.Combine(_sidecarDir, simpleName);
                return File.Exists(path) ? Assembly.LoadFrom(path) : null;
            };
        }

        private static void AddNativeSearchPath(string dir)
        {
            try
            {
                var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
                var parts = path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
                if (Array.IndexOf(parts, dir) < 0)
                    Environment.SetEnvironmentVariable("PATH", dir + Path.PathSeparator + path);
                SetDllDirectoryW(dir);
            }
            catch (Exception ex)
            {
                Log.Write("set paddle native dir failed: " + ex.Message);
            }
        }

        private static string ReadString(object o, string property)
            => o.GetType().GetProperty(property)?.GetValue(o) as string;

        private static int ReadInt(object o, string property)
        {
            var v = o.GetType().GetProperty(property)?.GetValue(o);
            return v is int i ? i : 0;
        }

        private static long ReadLong(object o, string property)
        {
            var v = o.GetType().GetProperty(property)?.GetValue(o);
            if (v is long l) return l;
            try { return Convert.ToInt64(v); } catch { return 0; }
        }

        private static List<OcrLineBox> ReadLines(object result)
        {
            var list = new List<OcrLineBox>();
            var enumerable = result.GetType().GetProperty("Lines")?.GetValue(result) as IEnumerable;
            if (enumerable == null)
                return list;

            foreach (var item in enumerable)
            {
                var t = item.GetType();
                var text = t.GetProperty("Text")?.GetValue(item) as string;
                var x = ToDouble(t.GetProperty("X")?.GetValue(item));
                var y = ToDouble(t.GetProperty("Y")?.GetValue(item));
                var w = ToDouble(t.GetProperty("W")?.GetValue(item));
                var h = ToDouble(t.GetProperty("H")?.GetValue(item));
                list.Add(new OcrLineBox { Text = OcrService.Tidy(text), X = x, Y = y, W = w, H = h });
            }
            return list;
        }

        private static double ToDouble(object v)
        {
            if (v == null) return 0;
            try { return Convert.ToDouble(v); } catch { return 0; }
        }
    }
}
