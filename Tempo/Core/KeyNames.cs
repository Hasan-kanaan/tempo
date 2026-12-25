using System.Text;

namespace Tempo.Core
{
    public static class KeyNames
    {
        public static string Get(int vk)
        {
            switch (vk)
            {
                case 0: return "Not set";
                case 1: return "Left click";
                case 2: return "Right click";
                case 4: return "Middle click";
                case 5: return "Mouse 4";
                case 6: return "Mouse 5";
                case 0x08: return "Backspace";
                case 0x09: return "Tab";
                case 0x0D: return "Enter";
                case 0x10: return "Shift";
                case 0x11: return "Ctrl";
                case 0x12: return "Alt";
                case 0x13: return "Pause";
                case 0x14: return "Caps Lock";
                case 0x1B: return "Esc";
                case 0x20: return "Space";
                case 0x21: return "Page Up";
                case 0x22: return "Page Down";
                case 0x23: return "End";
                case 0x24: return "Home";
                case 0x25: return "Left";
                case 0x26: return "Up";
                case 0x27: return "Right";
                case 0x28: return "Down";
                case 0x2C: return "Print Screen";
                case 0x2D: return "Insert";
                case 0x2E: return "Delete";
                case 0x5B: return "Left Win";
                case 0x5C: return "Right Win";
                case 0x5D: return "Menu";
                case 0x6A: return "Num *";
                case 0x6B: return "Num +";
                case 0x6D: return "Num -";
                case 0x6E: return "Num .";
                case 0x6F: return "Num /";
                case 0x90: return "Num Lock";
                case 0x91: return "Scroll Lock";
                case 0xA0: return "Left Shift";
                case 0xA1: return "Right Shift";
                case 0xA2: return "Left Ctrl";
                case 0xA3: return "Right Ctrl";
                case 0xA4: return "Left Alt";
                case 0xA5: return "Right Alt";
            }
            if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
            if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
            if (vk >= 0x60 && vk <= 0x69) return "Num " + (vk - 0x60);
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x6F);
            try
            {
                uint scan = Native.MapVirtualKey((uint)vk, 0);
                if (scan != 0)
                {
                    var sb = new StringBuilder(64);
                    if (Native.GetKeyNameText((int)(scan << 16), sb, 64) > 0) return sb.ToString();
                }
            }
            catch { }
            return "Key " + vk;
        }

        public static bool IsMouse(int vk) => vk >= 1 && vk <= 6 && vk != 3;
    }
}
