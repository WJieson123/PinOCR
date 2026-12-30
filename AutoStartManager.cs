using System;
using Microsoft.Win32;

namespace PinOCR
{
    /// <summary>
    /// 开机自启动：在当前用户注册表 `Run` 键下写/删本程序的 exe 路径。
    /// 只写 HKCU，不需要管理员权限；测试隔离环境（PINOCR_APPDATA）下不动注册表。
    /// </summary>
    internal static class AutoStartManager
    {
        private const string RunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "PinOCR";

        private static bool IsTestSandbox =>
            !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PINOCR_APPDATA"));

        /// <summary>按开关状态同步注册表：开启则写入 exe 路径，关闭则删除该启动项。</summary>
        public static void Sync(bool enabled)
        {
            if (IsTestSandbox)
                return;

            try
            {
                using (var runKey = Registry.CurrentUser.OpenSubKey(RunSubKey, true))
                {
                    if (runKey == null)
                        return;

                    if (enabled)
                    {
                        var exe = Environment.ProcessPath;
                        if (string.IsNullOrWhiteSpace(exe))
                            return;

                        // 路径可能含空格，整体包一层引号，和系统「启动」文件夹的写法一致
                        runKey.SetValue(ValueName, "\"" + exe + "\"");
                    }
                    else if (runKey.GetValue(ValueName) != null)
                    {
                        runKey.DeleteValue(ValueName, false);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Write("autostart sync failed: " + ex.Message);
            }
        }
    }
}
