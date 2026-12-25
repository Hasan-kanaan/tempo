using System;
using System.Runtime.InteropServices;

namespace Tempo.Core
{
    public enum MouseBtn { Left, Right, Middle, Back, Forward }

    /// <summary>Sends fake mouse and keyboard input to Windows (and so to the game in focus).</summary>
    public static class InputSender
    {
        private static readonly int InputSize = Marshal.SizeOf<Native.INPUT>();

        private static void Send(params Native.INPUT[] inputs) => Native.SendInput((uint)inputs.Length, inputs, InputSize);

        public static void MouseButton(MouseBtn b, bool down)
        {
            uint flags; uint data = 0;
            switch (b)
            {
                case MouseBtn.Right: flags = down ? Native.MOUSEEVENTF_RIGHTDOWN : Native.MOUSEEVENTF_RIGHTUP; break;
                case MouseBtn.Middle: flags = down ? Native.MOUSEEVENTF_MIDDLEDOWN : Native.MOUSEEVENTF_MIDDLEUP; break;
                case MouseBtn.Back: flags = down ? Native.MOUSEEVENTF_XDOWN : Native.MOUSEEVENTF_XUP; data = 1; break;
                case MouseBtn.Forward: flags = down ? Native.MOUSEEVENTF_XDOWN : Native.MOUSEEVENTF_XUP; data = 2; break;
                default: flags = down ? Native.MOUSEEVENTF_LEFTDOWN : Native.MOUSEEVENTF_LEFTUP; break;
            }
            var i = new Native.INPUT { type = Native.INPUT_MOUSE };
            i.U.mi = new Native.MOUSEINPUT { dwFlags = flags, mouseData = data };
            Send(i);
        }

        public static void Wheel(int notches)
        {
            var i = new Native.INPUT { type = Native.INPUT_MOUSE };
            i.U.mi = new Native.MOUSEINPUT { dwFlags = Native.MOUSEEVENTF_WHEEL, mouseData = unchecked((uint)(notches * 120)) };
            Send(i);
        }

        /// <summary>Moves the cursor to an exact screen pixel (works across multiple monitors).</summary>
        public static void MoveTo(int x, int y)
        {
            Native.SetCursorPos(x, y);
            // Also send an absolute move event so games that read raw mouse messages notice the new position.
            int vx = Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN), vy = Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN);
            int vw = Math.Max(1, Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN)), vh = Math.Max(1, Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN));
            var i = new Native.INPUT { type = Native.INPUT_MOUSE };
            i.U.mi = new Native.MOUSEINPUT
            {
                dx = (int)Math.Round((x - vx) * 65535.0 / Math.Max(1, vw - 1)),
                dy = (int)Math.Round((y - vy) * 65535.0 / Math.Max(1, vh - 1)),
                dwFlags = Native.MOUSEEVENTF_MOVE | Native.MOUSEEVENTF_ABSOLUTE | Native.MOUSEEVENTF_VIRTUALDESK
            };
            Send(i);
        }

        public static (int X, int Y) CursorPos()
        {
            Native.GetCursorPos(out var p);
            return (p.X, p.Y);
        }

        private static bool IsExtended(int vk) => vk switch
        {
            0x21 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 or 0x27 or 0x28 or 0x2D or 0x2E => true, // PgUp..arrows, Ins, Del
            0xA3 or 0xA5 or 0x5B or 0x5C or 0x5D or 0x6F or 0x90 or 0x2C => true,               // RCtrl, RAlt, Win, Apps, Num /, NumLock, PrtSc
            _ => false
        };

        /// <summary>Presses or releases a keyboard key. Uses hardware scan codes, which games read more reliably.</summary>
        public static void Key(int vk, bool down)
        {
            if (vk >= 1 && vk <= 6 && vk != 3)
            {
                // Mouse button stored as a "key"
                MouseButton(VkToMouse(vk), down);
                return;
            }
            ushort scan = (ushort)Native.MapVirtualKey((uint)vk, 0);
            uint flags = down ? 0u : Native.KEYEVENTF_KEYUP;
            if (IsExtended(vk)) flags |= Native.KEYEVENTF_EXTENDEDKEY;
            var i = new Native.INPUT { type = Native.INPUT_KEYBOARD };
            if (scan != 0)
                i.U.ki = new Native.KEYBDINPUT { wVk = (ushort)vk, wScan = scan, dwFlags = flags | Native.KEYEVENTF_SCANCODE };
            else
                i.U.ki = new Native.KEYBDINPUT { wVk = (ushort)vk, dwFlags = flags };
            Send(i);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern short VkKeyScanW(char ch);

        /// <summary>
        /// How to type one character: a real key (plus Shift) when the keyboard layout has one, which games accept,
        /// otherwise a Unicode character event (works in chat boxes and normal apps).
        /// </summary>
        public static (int vk, bool shift, bool unicode) CharKey(char c)
        {
            if (c == '\n') return (0x0D, false, false);
            if (c == '\t') return (0x09, false, false);
            short r = VkKeyScanW(c);
            if (r == -1) return (0, false, true);
            int mods = (r >> 8) & 0xFF;
            if ((mods & 6) != 0) return (0, false, true); // needs Ctrl/Alt (AltGr): safer as Unicode
            return (r & 0xFF, (mods & 1) != 0, false);
        }

        public static void Unicode(char c, bool down)
        {
            var i = new Native.INPUT { type = Native.INPUT_KEYBOARD };
            i.U.ki = new Native.KEYBDINPUT { wVk = 0, wScan = c, dwFlags = 0x0004u | (down ? 0u : Native.KEYEVENTF_KEYUP) };
            Send(i);
        }

        public static MouseBtn VkToMouse(int vk) => vk switch
        {
            2 => MouseBtn.Right,
            4 => MouseBtn.Middle,
            5 => MouseBtn.Back,
            6 => MouseBtn.Forward,
            _ => MouseBtn.Left
        };
    }
}
