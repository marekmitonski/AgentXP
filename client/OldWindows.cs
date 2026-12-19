// Różnice między starymi systemami: Windows 98 / ME (bez cmd.exe i części funkcji plikowych), 2000, XP i 7.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace AgentXP
{
    public static class OldWindows
    {
        /// Windows 98 lub ME. Zmienne tylko po to, żeby test mógł przejść tę ścieżkę na nowym systemie.
        public static bool Is9x = Environment.OSVersion.Platform == PlatformID.Win32Windows;
        public static string Shell9x = "command.com";

        public static string Name()
        {
            OperatingSystem o = Environment.OSVersion;
            int major = o.Version.Major, minor = o.Version.Minor;
            string n = "Windows";
            if (o.Platform == PlatformID.Win32Windows) n = minor >= 90 ? "Windows ME" : minor >= 10 ? "Windows 98" : "Windows 95";
            else if (major == 5) n = minor == 0 ? "Windows 2000" : minor == 1 ? "Windows XP" : "Windows XP x64 / Server 2003";
            else if (major == 6 && minor < 2) n = minor == 0 ? "Windows Vista" : "Windows 7";
            return n + " (" + o.VersionString + ")";
        }

        /// File.Replace istnieje dopiero od Windows 2000. Wywołujący ma już kopię starego pliku.
        public static void ReplaceFile(string tmp, string dest)
        {
            if (!Is9x) { File.Replace(tmp, dest, null, true); return; }
            string old = dest + ".axp~";
            File.Move(dest, old);
            try { File.Move(tmp, dest); }
            catch { File.Move(old, dest); throw; }
            File.Delete(old);
        }

        /// COMMAND.COM nie potrafi oddać wyniku przez potok, więc polecenie idzie przez plik .bat, a wynik przez plik tekstowy.
        public static ProcessStartInfo Command9x(string cmd, string dir, out string bat, out string result)
        {
            string name = Path.Combine(Path.GetTempPath(), "axp" + Guid.NewGuid().ToString("N").Substring(0, 5));
            bat = name + ".bat";
            result = name + ".txt";
            File.WriteAllText(bat, "@echo off\r\n" + cmd + "\r\n", Encoding.GetEncoding(FileOps.Oem));
            ProcessStartInfo si = new ProcessStartInfo(Shell9x, "/c " + bat + " > " + result);
            si.WorkingDirectory = dir;
            return si;
        }

        // ---------- zamykanie programu razem z tym, co uruchomił (taskkill jest dopiero w XP Professional) ----------

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        struct PROCESSENTRY32
        {
            public uint dwSize, cntUsage, th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID, cntThreads, th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
        }
        [DllImport("kernel32.dll")]
        static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)]
        static extern bool Process32First(IntPtr h, ref PROCESSENTRY32 e);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)]
        static extern bool Process32Next(IntPtr h, ref PROCESSENTRY32 e);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);

        public static void KillTree(Process root)
        {
            DateTime started;
            try { started = root.StartTime; } catch { started = DateTime.MinValue; }
            List<uint> tree = new List<uint>();
            tree.Add(unchecked((uint)root.Id));
            List<KeyValuePair<uint, uint>> all = new List<KeyValuePair<uint, uint>>(); // proces, rodzic
            IntPtr h = CreateToolhelp32Snapshot(2, 0); // TH32CS_SNAPPROCESS
            if (h != (IntPtr)(-1))
            {
                PROCESSENTRY32 e = new PROCESSENTRY32();
                e.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32));
                for (bool ok = Process32First(h, ref e); ok; ok = Process32Next(h, ref e))
                    all.Add(new KeyValuePair<uint, uint>(e.th32ProcessID, e.th32ParentProcessID));
                CloseHandle(h);
            }
            for (int i = 0; i < tree.Count; i++)
                foreach (KeyValuePair<uint, uint> p in all)
                    if (p.Value == tree[i] && p.Key != 0 && !tree.Contains(p.Key)) tree.Add(p.Key);

            try { if (!root.HasExited) root.Kill(); } catch { }
            for (int i = 1; i < tree.Count; i++)
                try
                {
                    using (Process p = Process.GetProcessById(unchecked((int)tree[i])))
                        // Numery procesów są używane ponownie: potomek nie może być starszy od rodzica.
                        // Windows 98 i ME nie podają czasu startu, tam wystarczy numer rodzica.
                        if (Is9x || p.StartTime >= started) p.Kill();
                }
                catch { } // już zamknięty
        }
    }
}
