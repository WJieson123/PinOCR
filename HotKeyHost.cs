using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace PinOCR
{
    /// <summary>全局热键宿主：用消息窗口接收 WM_HOTKEY。</summary>
    internal sealed class HotKeyHost : IDisposable
    {
        private readonly HwndSource _source;
        private readonly Dictionary<int, Action> _handlers = new Dictionary<int, Action>();
        private int _nextId = 0x4F00;

        public HotKeyHost()
        {
            var parameters = new HwndSourceParameters("PinOCR.HotKeys")
            {
                Width = 0,
                Height = 0,
                PositionX = 0,
                PositionY = 0,
                WindowStyle = 0,
                ParentWindow = new IntPtr(-3) // HWND_MESSAGE
            };

            _source = new HwndSource(parameters);
            _source.AddHook(WndProc);
        }

        public bool Register(uint modifiers, System.Windows.Forms.Keys key, string description, Action action)
        {
            var id = _nextId++;

            int error = 0;
            if (Native.Register(ref error, _source.Handle, id, modifiers, key))
            {
                _handlers[id] = action;
                Log.Write("hotkey OK: " + description + " id=" + id + " hwnd=" + _source.Handle);
                return true;
            }

            Log.Write("hotkey FAILED: " + description + " error=" + error);
            return false;
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Native.WM_HOTKEY && _handlers.TryGetValue(wParam.ToInt32(), out var action))
            {
                handled = true;
                Log.Write("WM_HOTKEY id=" + wParam.ToInt32());
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(action);
            }

            return IntPtr.Zero;
        }

        public void Dispose()
        {
            foreach (var id in _handlers.Keys)
                Native.Unregister(_source.Handle, id);

            _handlers.Clear();
            _source.RemoveHook(WndProc);
            _source.Dispose();
        }
    }
}
