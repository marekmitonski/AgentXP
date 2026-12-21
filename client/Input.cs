// Mysz i klawiatura sterowane przez agenta. mouse_event i keybd_event działają od Windows 95,
// a polskie znaki wpisuje SendInput z Unicode (od Windows 2000); w 98/ME tylko znaki z układu klawiatury.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace AgentXP
{
    static class Input
    {
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, int data, IntPtr extra);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);
        [DllImport("user32.dll")] static extern short VkKeyScan(char c);
        [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);

        [StructLayout(LayoutKind.Sequential)]
        struct KEYBDINPUT { public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra; }
        [StructLayout(LayoutKind.Sequential)]
        struct INPUT { public uint Type; public KEYBDINPUT Ki; public long Pad; } // rozmiar jak w Windows: 28 bajtów (32 bity), 40 (64 bity)

        const uint LeftDown = 2, LeftUp = 4, RightDown = 8, RightUp = 16, Wheel = 0x800, KeyUp = 2, Extended = 1, Unicode = 4;

        static void Pause(int ms) { Thread.Sleep(ms); } // stare programy nie nadążają za zdarzeniami wysłanymi naraz

        public static void Click(int x, int y, bool right, bool twice)
        {
            SetCursorPos(x, y);
            Pause(60);
            for (int i = 0; i < (twice ? 2 : 1); i++)
            {
                mouse_event(right ? RightDown : LeftDown, 0, 0, 0, IntPtr.Zero);
                Pause(30);
                mouse_event(right ? RightUp : LeftUp, 0, 0, 0, IntPtr.Zero);
                Pause(60);
            }
        }

        public static void Drag(int x, int y, int x2, int y2)
        {
            SetCursorPos(x, y);
            Pause(60);
            mouse_event(LeftDown, 0, 0, 0, IntPtr.Zero);
            for (int i = 1; i <= 10; i++) { Pause(25); SetCursorPos(x + (x2 - x) * i / 10, y + (y2 - y) * i / 10); }
            Pause(60);
            mouse_event(LeftUp, 0, 0, 0, IntPtr.Zero);
        }

        /// Dodatnie = w dół.
        public static void Scroll(int x, int y, int clicks)
        {
            SetCursorPos(x, y);
            Pause(60);
            mouse_event(Wheel, 0, 0, -120 * clicks, IntPtr.Zero);
        }

        public static void Type(string text)
        {
            foreach (char c in text.Replace("\r\n", "\n"))
            {
                if (c == '\n') { Press(0x0D); continue; }
                if (c == '\t') { Press(0x09); continue; }
                if (!OldWindows.Is9x) { UnicodeChar(c); Pause(8); continue; }
                short k = VkKeyScan(c);
                if (k == -1) throw new OpError("Tego znaku nie da się wpisać na tym komputerze: " + c);
                List<byte> mods = new List<byte>();
                if ((k & 0x100) != 0) mods.Add(0x10);
                if ((k & 0x200) != 0) mods.Add(0x11);
                if ((k & 0x400) != 0) mods.Add(0x12);
                Combo(mods, (byte)(k & 0xFF));
            }
        }

        static void UnicodeChar(char c)
        {
            INPUT[] i = new INPUT[2];
            for (int n = 0; n < 2; n++) { i[n].Type = 1; i[n].Ki.Scan = c; i[n].Ki.Flags = Unicode | (n == 1 ? KeyUp : 0); }
            if (SendInput(2, i, Marshal.SizeOf(typeof(INPUT))) != 2) throw new OpError("System nie przyjął wpisywanego tekstu.");
        }

        static readonly Dictionary<string, byte> Names = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        static readonly byte[] ExtendedKeys = { 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x5B };

        static Input()
        {
            string[] n = { "enter", "tab", "esc", "escape", "backspace", "delete", "del", "insert", "home", "end", "pageup", "pagedown",
                "up", "down", "left", "right", "space", "ctrl", "control", "shift", "alt", "win", "windows", "menu" };
            byte[] v = { 0x0D, 0x09, 0x1B, 0x1B, 0x08, 0x2E, 0x2E, 0x2D, 0x24, 0x23, 0x21, 0x22, 0x26, 0x28, 0x25, 0x27, 0x20, 0x11, 0x11, 0x10, 0x12, 0x5B, 0x5B, 0x5D };
            for (int i = 0; i < n.Length; i++) Names[n[i]] = v[i];
            for (int i = 1; i <= 12; i++) Names["f" + i] = (byte)(0x6F + i);
        }

        /// Np. "enter", "ctrl+s", "alt+f4", "shift+tab".
        public static void Keys(string combo)
        {
            List<byte> keys = new List<byte>();
            foreach (string part in combo.Split('+'))
            {
                string p = part.Trim();
                byte vk;
                if (Names.TryGetValue(p, out vk)) keys.Add(vk);
                else if (p.Length == 1 && char.IsLetterOrDigit(p[0]) && p[0] < 128) keys.Add((byte)char.ToUpperInvariant(p[0]));
                else throw new OpError("Nieznany klawisz: " + p);
            }
            if (keys.Count == 0) throw new OpError("Nie podano klawisza.");
            byte last = keys[keys.Count - 1];
            keys.RemoveAt(keys.Count - 1);
            Combo(keys, last);
        }

        static void Press(byte vk, bool up) { keybd_event(vk, 0, (up ? KeyUp : 0) | (Array.IndexOf(ExtendedKeys, vk) >= 0 ? Extended : 0), IntPtr.Zero); }

        static void Combo(List<byte> mods, byte key)
        {
            foreach (byte m in mods) { Press(m, false); Pause(15); }
            Press(key, false);
            Pause(30);
            Press(key, true);
            for (int i = mods.Count - 1; i >= 0; i--) { Pause(15); Press(mods[i], true); }
            Pause(40);
        }

        static void Press(byte vk) { Press(vk, false); Pause(20); Press(vk, true); }
    }
}
