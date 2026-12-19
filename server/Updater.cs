// Aktualizacje z wydań na GitHubie. Pobiera je tylko serwer, bo Windows XP nie połączy się już z GitHubem (brak TLS 1.2);
// klient dostaje swój nowy program od serwera.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace AgentXP
{
    public class Updater
    {
        const string Latest = "https://api.github.com/repos/marekmitonski/AgentXP/releases/latest";
        const string ServerFile = "AgentXP-Serwer.exe", ClientFile = "AgentXP-Klient.exe";

        readonly object sync = new object();
        readonly Action<string> log;
        string notified = "";

        /// Pobrana nowsza wersja, gotowa do zainstalowania ("" = nie ma).
        public string Ready { get; private set; }
        public string Status { get; private set; }
        public event Action Changed = delegate { };

        static string Dir { get { return Path.Combine(Ini.Dir, "aktualizacja"); } }
        static string Local(string file, string version) { return Path.Combine(Dir, Path.GetFileNameWithoutExtension(file) + "-" + version + ".exe"); }

        public Updater(Action<string> logger) { log = logger; Ready = ""; Status = ""; }

        public void Start()
        {
            new Thread(() =>
            {
                while (true)
                {
                    Check();
                    Thread.Sleep(TimeSpan.FromHours(6));
                }
            }) { IsBackground = true }.Start();
        }

        public void Check()
        {
            lock (sync)
            {
                Set("Sprawdzam aktualizacje...");
                try { Set(CheckNow()); }
                catch (WebException e)
                {
                    var r = e.Response as HttpWebResponse;
                    Set(r != null && r.StatusCode == HttpStatusCode.NotFound ? "Na GitHubie nie ma jeszcze żadnego wydania."
                        : "Nie udało się sprawdzić aktualizacji: " + e.Message);
                }
                catch (Exception e) { Set("Aktualizacja nie powiodła się: " + e.Message); log(Status); }
            }
        }

        void Set(string s) { Status = s; Changed(); }

        static WebClient Web()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var w = new WebClient();
            w.Headers[HttpRequestHeader.UserAgent] = "AgentXP"; // GitHub wymaga jakiejkolwiek nazwy
            return w;
        }

        string CheckNow()
        {
            Dictionary<string, object> rel;
            using (var w = Web()) rel = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(w.DownloadString(Latest));
            string v = ((string)rel["tag_name"]).TrimStart('v');
            if (App.Newer(App.Version, v)) return "Masz wersję " + App.Version + ", nowszą niż wydana (" + v + ").";

            Directory.CreateDirectory(Dir);
            var assets = ((object[])rel["assets"]).Cast<Dictionary<string, object>>().ToList();
            // Program klienta pobieramy też dla bieżącej wersji, żeby zaktualizować stare komputery.
            Fetch(assets, ClientFile, v);
            if (!App.Newer(v, App.Version)) return "Masz najnowszą wersję (" + App.Version + ").";

            Fetch(assets, ServerFile, v);
            Ready = v;
            if (notified != v) { notified = v; log("Pobrano nową wersję " + v + ". Można ją zainstalować w zakładce \"Parowanie i ustawienia\"."); }
            return "Pobrano nową wersję " + v + " (masz " + App.Version + ").";
        }

        static void Fetch(List<Dictionary<string, object>> assets, string file, string version)
        {
            string dest = Local(file, version);
            if (File.Exists(dest)) return;
            var a = assets.FirstOrDefault(x => (string)x["name"] == file);
            if (a == null) throw new IOException("w wydaniu " + version + " brakuje pliku " + file + ".");
            byte[] data;
            using (var w = Web()) data = w.DownloadData((string)a["browser_download_url"]);
            object digest;
            a.TryGetValue("digest", out digest);
            using (var sha = SHA256.Create())
                if ("sha256:" + BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant() != digest as string)
                    throw new IOException("suma kontrolna pliku " + file + " się nie zgadza.");
            string tmp = dest + ".tmp";
            File.WriteAllBytes(tmp, data);
            if (App.VersionOf(tmp) != version) { File.Delete(tmp); throw new IOException("plik " + file + " ma inny numer wersji niż wydanie."); }
            File.Move(tmp, dest);
        }

        /// Program klienta w wersji tego serwera albo null.
        public static byte[] ClientExe()
        {
            foreach (var f in new[] { Local(ClientFile, App.Version), Path.Combine(Application.StartupPath, ClientFile) })
                try { if (File.Exists(f) && App.VersionOf(f) == App.Version) return File.ReadAllBytes(f); }
                catch (IOException) { }
            return null;
        }

        public void Install() { App.ReplaceAndRestart(Local(ServerFile, Ready)); }
    }
}
