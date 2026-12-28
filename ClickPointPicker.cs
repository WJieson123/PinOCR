using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace PinOCR
{
    /// <summary>
    /// 让用户「按一下滚轮（中键）」来指定自动点击截图的点击点。
    /// 好处：点击点可以落在贴图区域之外（比如区域边上的「刷新」「下一页」按钮），
    /// 只要那块按钮在屏幕上、按滚轮时鼠标停在它上面就行。
    ///
    /// 实现用 WH_MOUSE_LL 低级鼠标钩子而不是轮询：钩子会把这次中键「吞掉」
    /// （返回 1，不往下传），所以按下滚轮不会在浏览器里触发自动滚动、也不会把链接开成新标签页。
    /// 钩子装在调用线程（UI 线程，有消息泵）上，回调也在 UI 线程跑。
    /// </summary>
    internal static class ClickPointPicker
    {
        /// <summary>等待一次滚轮按下，返回那一点的物理屏幕坐标；用户取消（token 取消）返回 null。</summary>
        internal static async Task<Point?> PickAsync(CancellationToken token)
        {
            if (token.IsCancellationRequested)
                return null;

            var tcs = new TaskCompletionSource<Point?>(TaskCreationOptions.RunContinuationsAsynchronously);
            Native.LowLevelMouseProc proc = null;
            var hook = IntPtr.Zero;
            var down = false;
            var picked = default(Point);

            proc = (nCode, wParam, lParam) =>
            {
                if (nCode >= 0)
                {
                    var msg = wParam.ToInt32();

                    if (msg == Native.WM_MBUTTONDOWN && !down)
                    {
                        var info = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
                        picked = new Point(info.pt.X, info.pt.Y);
                        down = true;
                        return (IntPtr)1;      // 吞掉中键按下，避免页面自己进入自动滚动
                    }

                    if (msg == Native.WM_MBUTTONUP && down)
                    {
                        down = false;
                        tcs.TrySetResult(picked);
                        return (IntPtr)1;      // 对应的抬起也吞掉
                    }
                }

                return Native.CallNextHookEx(hook, nCode, wParam, lParam);
            };

            hook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, proc,
                Native.GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero)
            {
                Log.Write("clickpick: SetWindowsHookEx failed, err=" + Marshal.GetLastWin32Error());
                return null;
            }

            Log.Write("clickpick: 等待按下滚轮选点击点…");

            // 顺手盯着 Esc：想放弃时按 Esc 就取消，不用去点牌子上的按钮
            _ = Task.Run(async () =>
            {
                while (!tcs.Task.IsCompleted)
                {
                    if ((Native.GetAsyncKeyState(Native.VK_ESCAPE) & 0x8000) != 0)
                    {
                        tcs.TrySetResult(null);
                        return;
                    }

                    await Task.Delay(60);
                }
            });

            using (token.Register(() => tcs.TrySetResult(null)))
            {
                var result = await tcs.Task;

                try { Native.UnhookWindowsHookEx(hook); } catch { }
                GC.KeepAlive(proc);            // 别让委托在钩子还挂着时被回收

                Log.Write(result.HasValue
                    ? "clickpick: 选中点击点 " + result.Value.X + "," + result.Value.Y
                    : "clickpick: 取消（没选点击点）");

                return result;
            }
        }
    }
}
