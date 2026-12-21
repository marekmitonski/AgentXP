// Uruchamianie razem z Windows. Ustawienie jest w pliku .ini, a wpis w rejestrze program poprawia przy każdym starcie,
// więc przetrwa aktualizację, przeniesienie pliku i zmianę jego nazwy.
using System;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AgentXP
{
    public static class Autostart
    {
        public const string Background = "--w-tle";
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";

        // Windows 98 i ME czytają wpisy wspólne dla komputera.
        static RegistryKey Root { get { return Environment.OSVersion.Platform == PlatformID.Win32Windows ? Registry.LocalMachine : Registry.CurrentUser; } }

        // Kopie testowe (z własnym folderem ustawień) nie mogą ruszać wpisu prawdziwego programu.
        public static string Name(string app) { return Environment.GetEnvironmentVariable("AGENTXP_HOME") == null ? app : app + " (test)"; }

        public static bool Exists(string app)
        {
            try { using (RegistryKey k = Root.OpenSubKey(Key)) return k != null && k.GetValue(Name(app)) != null; }
            catch (Exception) { return false; }
        }

        /// Zwraca opis błędu albo null.
        public static string Apply(string app, bool on)
        {
            try
            {
                using (RegistryKey k = Root.CreateSubKey(Key))
                {
                    string cmd = "\"" + Application.ExecutablePath + "\" " + Background;
                    if (!on) k.DeleteValue(Name(app), false);
                    else if (!cmd.Equals(k.GetValue(Name(app)) as string)) k.SetValue(Name(app), cmd);
                }
                return null;
            }
            catch (Exception e) { return e.Message; }
        }
    }
}
