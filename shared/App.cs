// Wersja programu i podmiana uruchomionego pliku na nowszy.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

[assembly: AssemblyFileVersion(AgentXP.App.Version)]

namespace AgentXP
{
    public static class App
    {
        public const string Version = "1.6.0"; // trzecią liczbę nadaje GitHub przy wydaniu (.github/workflows/wydanie.yml)

        [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
        static extern bool DeleteFile(string name);

        /// Plik pobrany przeglądarką ma znacznik "z internetu". Przez niego Windows przy autostarcie
        /// pokazuje okienko "czy na pewno uruchomić?" i program nie startuje, dopóki ktoś nie kliknie.
        public static void Unblock()
        {
            try { DeleteFile(Application.ExecutablePath + ":Zone.Identifier"); } catch { }
        }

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

        /// Ikona programu w podanym rozmiarze (wbudowana przez build.cmd).
        public static System.Drawing.Icon Icon(int size)
        {
            using (Stream s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("ikona.ico"))
                return s == null ? System.Drawing.SystemIcons.Application : new System.Drawing.Icon(s, size, size);
        }

        /// Uruchamia program od nowa (np. po zmianie języka). Po powrocie trzeba się zamknąć.
        public static void Restart()
        {
            Process.Start(Application.ExecutablePath, "--po-aktualizacji " + Process.GetCurrentProcess().Id);
        }

        /// Działającego programu nie można nadpisać, ale można zmienić mu nazwę. Po powrocie trzeba się zamknąć.
        public static void ReplaceAndRestart(string newExe, bool windows9x)
        {
            if (windows9x) { ReplaceByBatch(newExe); return; }
            string me = Application.ExecutablePath, old = me + ".old";
            if (File.Exists(old)) File.Delete(old);
            File.Move(me, old);
            try
            {
                File.Copy(newExe, me);
                Restart();
            }
            catch
            {
                File.Delete(me);
                File.Move(old, me);
                throw;
            }
        }

        /// Windows 98 i ME nie pozwalają nawet zmienić nazwy działającego programu, więc podmienia go plik .bat po zamknięciu.
        static void ReplaceByBatch(string newExe)
        {
            string me = Application.ExecutablePath, next = me + ".new", bat = Path.Combine(Path.GetTempPath(), "axpnowy.bat");
            File.Copy(newExe, next, true); // gdy brakuje miejsca lub praw, błąd będzie teraz, a stary program zostanie
            File.WriteAllText(bat, "@echo off\r\n:czekaj\r\n"
                + "del \"" + me + "\" >nul\r\nif exist \"" + me + "\" goto czekaj\r\nren \"" + next + "\" \"" + Path.GetFileName(me) + "\"\r\nstart " + ShortPath(me) + "\r\n",
                System.Text.Encoding.Default);
            ProcessStartInfo si = new ProcessStartInfo("command.com", "/c " + bat);
            si.UseShellExecute = false;
            si.CreateNoWindow = true;
            Process.Start(si);
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Auto)]
        static extern int GetShortPathName(string path, System.Text.StringBuilder result, int size);

        static string ShortPath(string p)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(300);
            return GetShortPathName(p, sb, sb.Capacity) > 0 ? sb.ToString() : p;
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
