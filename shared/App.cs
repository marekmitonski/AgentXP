// Wersja programu i podmiana uruchomionego pliku na nowszy.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyFileVersion(AgentXP.App.Version)]

namespace AgentXP
{
    public static class App
    {
        public const string Version = "1.4.0"; // trzecią liczbę nadaje GitHub przy wydaniu (.github/workflows/wydanie.yml)

        /// Czy a jest nowsza niż b. Nieczytelny numer nigdy nie jest nowszy.
        public static bool Newer(string a, string b)
        {
            try { return new System.Version(a).CompareTo(new System.Version(b)) > 0; }
            catch (Exception) { return false; }
        }

        public static string VersionOf(string exe)
        {
            string v = FileVersionInfo.GetVersionInfo(exe).FileVersion;
            return v == null ? "" : v.Trim();
        }

        /// Działającego programu nie można nadpisać, ale można zmienić mu nazwę. Po powrocie trzeba się zamknąć.
        public static void ReplaceAndRestart(string newExe)
        {
            string me = Application.ExecutablePath, old = me + ".old";
            if (File.Exists(old)) File.Delete(old);
            File.Move(me, old);
            try
            {
                File.Copy(newExe, me);
                Process.Start(me, "--po-aktualizacji " + Process.GetCurrentProcess().Id);
            }
            catch
            {
                File.Delete(me);
                File.Move(old, me);
                throw;
            }
        }

        /// Wywołać na początku programu: czeka na zamknięcie poprzedniej wersji i usuwa jej plik.
        public static void FinishUpdate(string[] args)
        {
            int pid;
            if (args.Length == 2 && args[0] == "--po-aktualizacji" && int.TryParse(args[1], out pid))
                try { using (Process p = Process.GetProcessById(pid)) p.WaitForExit(20000); }
                catch (ArgumentException) { } // już zamknięta
            try { File.Delete(Application.ExecutablePath + ".old"); } catch (Exception) { } // usunie się następnym razem
        }
    }
}
