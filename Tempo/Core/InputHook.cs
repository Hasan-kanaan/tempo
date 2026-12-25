using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Threading;

namespace Tempo.Core
{
    /// <summary>
    /// Listens to every key and mouse button system-wide (even while a game has focus).
    /// Mouse buttons are reported with their virtual-key codes: 1 left, 2 right, 4 middle, 5 side back, 6 side forward.
    /// The hooks live on their own high-priority thread. Windows gives a hook very little time to answer and silently
    /// removes one that is slow too often, which could happen while the PC is still busy starting up.
    /// Input that Tempo itself sends is ignored, so a macro can never trigger itself.
    /// </summary>
    public sealed class InputHook : IDisposable
    {
        public sealed class InputEvent
        {
            public int Vk;
            public int Scan;        // hardware scan code (keyboard only)
            public bool Down;
            public bool IsMouse;
            public int X, Y;
            public long Ticks;      // Stopwatch timestamp
            public bool Ctrl;       // Ctrl was held at that moment
        }

        /// <summary>Raised on the hook thread: hand the work to another thread and return at once.</summary>
        public event Action<InputEvent> Input;
        /// <summary>Says whether to keep an input from reaching other programs. Called on the hook thread.</summary>
        public Func<InputEvent, bool> Swallow { get; set; }

        private Thread _thread;
        private Dispatcher _loop;

        private IntPtr _kbHook = IntPtr.Zero, _mouseHook = IntPtr.Zero;
        private readonly Native.HookProc _kbProc, _mouseProc; // keep delegates alive

        public InputHook()
        {
            _kbProc = KeyboardProc;
            _mouseProc = MouseProc;
        }

        public void Start()
        {
            if (_thread != null) return;
            using var ready = new ManualResetEventSlim();
            _thread = new Thread(() =>
            {
                _loop = Dispatcher.CurrentDispatcher;
                var mod = Native.GetModuleHandle(null);
                _kbHook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _kbProc, mod, 0);
                _mouseHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _mouseProc, mod, 0);
                ready.Set();
                Dispatcher.Run(); // Windows calls the hooks through this thread's message loop
                Native.UnhookWindowsHookEx(_kbHook);
                Native.UnhookWindowsHookEx(_mouseHook);
            }) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Input hooks" };
            _thread.Start();
            ready.Wait();
        }

        public void Dispose()
        {
            if (_thread == null) return;
            _loop.InvokeShutdown();
            _thread.Join(1000);
            _thread = null;
        }

        private IntPtr KeyboardProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                var data = System.Runtime.InteropServices.Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam);
                if ((data.flags & Native.LLKHF_INJECTED) == 0)
                {
                    int msg = wParam.ToInt32();
                    bool down = msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN;
                    bool up = msg == Native.WM_KEYUP || msg == Native.WM_SYSKEYUP;
                    if (down || up)
                    {
                        Native.GetCursorPos(out var p);
                        var e = new InputEvent { Vk = (int)data.vkCode, Scan = (int)data.scanCode, Down = down, IsMouse = false, X = p.X, Y = p.Y, Ticks = Stopwatch.GetTimestamp() };
                        if (Raise(e)) return (IntPtr)1;
                    }
                }
            }
            return Native.CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        private IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                int msg = wParam.ToInt32();
                if (msg != Native.WM_MOUSEMOVE)
                {
                    var data = System.Runtime.InteropServices.Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
                    if ((data.flags & Native.LLMHF_INJECTED) == 0)
                    {
                        int vk = 0; bool down = false;
                        switch (msg)
                        {
                            case Native.WM_LBUTTONDOWN: vk = 1; down = true; break;
                            case Native.WM_LBUTTONUP: vk = 1; break;
                            case Native.WM_RBUTTONDOWN: vk = 2; down = true; break;
                            case Native.WM_RBUTTONUP: vk = 2; break;
                            case Native.WM_MBUTTONDOWN: vk = 4; down = true; break;
                            case Native.WM_MBUTTONUP: vk = 4; break;
                            case Native.WM_XBUTTONDOWN: vk = ((data.mouseData >> 16) & 0xFFFF) == 1 ? 5 : 6; down = true; break;
                            case Native.WM_XBUTTONUP: vk = ((data.mouseData >> 16) & 0xFFFF) == 1 ? 5 : 6; break;
                        }
                        if (vk != 0)
                        {
                            var e = new InputEvent { Vk = vk, Down = down, IsMouse = true, X = data.pt.X, Y = data.pt.Y, Ticks = Stopwatch.GetTimestamp() };
                            if (Raise(e)) return (IntPtr)1;
                        }
                    }
                }
            }
            return Native.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        /// <summary>Passes the input on. True means swallow it.</summary>
        private bool Raise(InputEvent e)
        {
            try
            {
                e.Ctrl = (Native.GetAsyncKeyState(0x11) & 0x8000) != 0;
                bool swallow = Swallow?.Invoke(e) == true;
                Input?.Invoke(e);
                return swallow;
            }
            catch (Exception ex) { Debug.WriteLine(ex); return false; }
        }
    }
}
