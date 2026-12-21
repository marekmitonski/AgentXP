// Test bez okna: sprawdza zabezpieczenia FileOps, a z parametrem "czat" całą drogę
// klient -> serwer -> Claude -> klient (serwer musi działać; zużywa limit konta Claude).
// SmokeTest.exe <folder testowy> [czat <kod> <wiadomość> [tak|nie|stop]]
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace AgentXP
{
    static class SmokeTest
    {
        static int failed;
        static FileOps ops;
        static string asked;
        static bool answer = true;

        static void Check(string name, bool ok) { Console.WriteLine((ok ? "OK    " : "BŁĄD  ") + name); if (!ok) failed++; }
        static Msg Op(string op, string path) { return new Msg("req").Set("op", op).Set("path", path); }
        static Msg Do(Msg m) { asked = null; return ops.Execute(m); }
        static bool Ok(Msg m) { return m.Num("ok") == 1; }
        static Msg Put(string path, string text)
        {
            return Op("put", path).Set("upload", Guid.NewGuid().ToString()).Set("first", 1).Set("last", 1).Set("data", text);
        }

        static int Main(string[] a)
        {
            Console.OutputEncoding = Encoding.UTF8;
            string root = Path.GetFullPath(a[0]);
            ops = new FileOps();
            ops.Approve = delegate(Turn u, string k, string t) { asked = k; return answer; };
            if (a.Length > 1) return Chat(root, a);

            string rw = Path.Combine(root, "rw"), ro = Path.Combine(root, "ro"), outside = Path.Combine(root, "rw-obok");
            foreach (string d in new string[] { rw, ro, outside }) Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(outside, "tajne.txt"), "tajne");
            File.WriteAllText(Path.Combine(ro, "a.txt"), "Zażółć gęślą", Encoding.GetEncoding(1250));
            ops.Shares = new List<Share>(new Share[] { new Share(rw, true), new Share(ro, false) });

            Crypto();
            Servers();
            ops.Mode = FileOps.AskDangerous;
            Check("odczyt z udostępnionego", Ok(Do(Op("read", ro + "\\a.txt"))));
            Check("folder o podobnej nazwie jest poza zakresem", !Ok(Do(Op("read", outside + "\\tajne.txt"))));
            Check("wyjście przez ..", !Ok(Do(Op("read", rw + "\\..\\rw-obok\\tajne.txt"))));
            Check("ścieżka \\\\?\\", !Ok(Do(Op("read", "\\\\?\\" + outside + "\\tajne.txt"))));
            Check("ścieżka względna", !Ok(Do(Op("read", "tajne.txt"))));
            Check("strumień NTFS", !Ok(Do(Put(rw + "\\a.txt:ukryty", "x"))));
            Check("zapis w folderze tylko do odczytu", !Ok(Do(Put(ro + "\\b.txt", "x"))));
            Check("usuwanie w folderze tylko do odczytu", !Ok(Do(Op("delete", ro + "\\a.txt"))));
            Check("folder ustawień zablokowany", SettingsBlocked());

            string f = rw + "\\sub\\n.txt";
            Check("nowy plik", Ok(Do(Put(f, "raz"))) && File.ReadAllText(f) == "raz" && asked == null);
            Check("nadpisanie", Ok(Do(Put(f, "dwa"))) && File.ReadAllText(f) == "dwa");
            string[] copies = Directory.GetFiles(Path.Combine(Ini.Dir, "kopie"), "*n.txt", SearchOption.AllDirectories);
            Check("kopia poprzedniej wersji", copies.Length > 0 && File.ReadAllText(copies[copies.Length - 1]) == "raz");
            Check("bez śmieci po zapisie", Directory.GetFiles(rw + "\\sub").Length == 1);
            Check("pusty plik", Ok(Do(Put(rw + "\\pusty.txt", ""))) && new FileInfo(rw + "\\pusty.txt").Length == 0);

            ops.Mode = FileOps.AskAll; answer = false;
            Check("odmowa zapisu", !Ok(Do(Put(f, "trzy"))) && asked == "write" && File.ReadAllText(f) == "dwa");
            ops.Mode = FileOps.AskDangerous;
            Check("odmowa usunięcia", !Ok(Do(Op("delete", f))) && asked == "delete" && File.Exists(f));
            Check("odmowa polecenia", !Ok(Do(Op("run", "").Set("command", "echo x"))) && asked == "run");
            answer = true;

            Msg r = Do(Op("run", "").Set("command", "echo zażółć & echo \"a b\" & exit 3"));
            string o = Encoding.GetEncoding(FileOps.Oem).GetString(r.Bytes("data"));
            Check("polecenie: wynik i kod", Ok(r) && r.Num("exit") == 3 && o.Contains("\"a b\""));
            DateTime t0 = DateTime.Now;
            r = Do(Op("run", "").Set("command", "ping -n 30 127.0.0.1").Set("timeout", 1));
            Check("limit czasu polecenia", r.Num("timedout") == 1 && (DateTime.Now - t0).TotalSeconds < 10);
            new Thread(delegate() { Thread.Sleep(700); ops.CancelAll(); }).Start();
            t0 = DateTime.Now;
            r = Do(Op("run", "").Set("command", "ping -n 30 127.0.0.1"));
            Check("Stop przerywa polecenie", !Ok(r) && (DateTime.Now - t0).TotalSeconds < 10);

            string other = null;
            Thread two = new Thread(delegate() { other = ops.Execute(Op("run", "").Set("thread", "B").Set("command", "ping -n 3 127.0.0.1 >nul & echo koniec")).Str("ok"); });
            two.Start();
            new Thread(delegate() { Thread.Sleep(700); ops.EndTurn("A"); }).Start();
            r = Do(Op("run", "").Set("thread", "A").Set("command", "ping -n 30 127.0.0.1"));
            two.Join();
            Check("Stop w jednym wątku nie przerywa drugiego", !Ok(r) && other == "1");

            Check("szukanie w treści (cp1250)", Do(Op("find", ro).Set("text", "GĘŚLĄ")).Str("text").Contains("a.txt:1:"));
            Check("szukanie po nazwie", Do(Op("find", rw).Set("name", "*.TXT")).Str("text").Contains("n.txt"));
            Check("kopiowanie folderu", Ok(Do(Op("copy", rw + "\\sub").Set("to", rw + "\\sub2"))) && File.Exists(rw + "\\sub2\\n.txt"));
            Check("zmiana nazwy", Ok(Do(Op("move", rw + "\\sub2").Set("to", rw + "\\sub3"))) && !Directory.Exists(rw + "\\sub2"));
            Check("przeniesienie nie nadpisuje", !Ok(Do(Op("move", rw + "\\pusty.txt").Set("to", f))));
            Check("usunięcie do Kosza", Ok(Do(Op("delete", rw + "\\sub3"))) && !Directory.Exists(rw + "\\sub3"));
            Check("nie można usunąć udostępnionego folderu", !Ok(Do(Op("delete", rw))));

            ScreenConsent();
            Undo(rw);
            Old9x(rw);
            Languages();

            Console.WriteLine(failed == 0 ? "Wszystko działa." : "Błędów: " + failed);
            return failed;
        }

        static void ScreenConsent()
        {
            int shots = 0;
            ops.TakeScreen = delegate { shots++; return new Msg("shot").Set("data", new byte[] { 1 }); };
            answer = false;
            Check("odmowa zrzutu ekranu", !Ok(Do(Op("screen", ""))) && asked == "screen" && shots == 0);
            answer = true;
            Check("zrzut ekranu po zgodzie", Ok(Do(Op("screen", ""))) && asked == "screen" && shots == 1);
            ops.Mode = FileOps.AskNever;
            Check("zrzut bez pytania, gdy tak ustawiono", Ok(Do(Op("screen", ""))) && asked == null && shots == 2);
            ops.Mode = FileOps.AskDangerous;

            int moves = 0;
            ops.Steer = delegate(string th, Msg q) { moves++; return new Msg("shot").Set("data", new byte[] { 2 }); };
            answer = false;
            Check("odmowa sterowania", !Ok(Do(Op("input", "").Set("thread", "S").Set("action", "click"))) && asked == "control" && moves == 0);
            answer = true;
            Check("sterowanie po zgodzie", Ok(Do(Op("input", "").Set("thread", "S").Set("action", "click"))) && asked == "control" && moves == 1);
            Check("w tej samej odpowiedzi bez pytania", Ok(Do(Op("input", "").Set("thread", "S").Set("action", "key"))) && asked == null && moves == 2
                && Ok(Do(Op("screen", "").Set("thread", "S"))) && asked == null);
            ops.EndTurn("S");
            Check("nowa odpowiedź pyta od nowa", Ok(Do(Op("input", "").Set("thread", "S").Set("action", "click"))) && asked == "control");
            ops.EndTurn("S");
        }

        // Narysowany ekran z oknem błędu. Udaje ekran dwa razy większy od obrazu, żeby sprawdzić przeliczanie współrzędnych.
        static readonly System.Drawing.Rectangle OkButton = new System.Drawing.Rectangle(700, 640, 200, 70);
        static System.Drawing.Point clicked = new System.Drawing.Point(-1, -1);

        static Msg FakeDesktop(bool closed)
        {
            using (System.Drawing.Bitmap b = new System.Drawing.Bitmap(1600, 1200))
            using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(b))
            using (System.Drawing.Font f = new System.Drawing.Font("Arial", 26))
            {
                g.Clear(System.Drawing.Color.Teal);
                if (!closed)
                {
                    g.FillRectangle(System.Drawing.Brushes.Silver, 400, 400, 800, 360);
                    g.FillRectangle(System.Drawing.Brushes.Navy, 400, 400, 800, 50);
                    g.DrawString("Drukarka", f, System.Drawing.Brushes.White, 410, 405);
                    g.DrawString("Brak papieru w podajniku.", f, System.Drawing.Brushes.Black, 440, 500);
                    g.FillRectangle(System.Drawing.Brushes.Gainsboro, OkButton);
                    g.DrawRectangle(System.Drawing.Pens.Black, OkButton);
                    g.DrawString("OK", f, System.Drawing.Brushes.Black, OkButton.X + 70, OkButton.Y + 15);
                }
                return new Msg("shot").Set("data", Pictures.Prepare(b)).Set("sx", 0).Set("sy", 0).Set("sw", 3200).Set("sh", 2400);
            }
        }

        /// Narysowany "ekran", żeby test nie wysyłał do Claude prawdziwego pulpitu.
        static byte[] FakeScreen()
        {
            using (System.Drawing.Bitmap b = new System.Drawing.Bitmap(800, 600))
            using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(b))
            using (System.Drawing.Font f = new System.Drawing.Font("Arial", 28))
            {
                g.Clear(System.Drawing.Color.Teal);
                g.DrawString("Błąd 0x7319: brak papieru", f, System.Drawing.Brushes.White, 100, 250);
                return Pictures.Prepare(b);
            }
        }

        static string UndoLast(string thread)
        {
            Journal j = ops.LastChanges(thread);
            return j == null ? null : ops.Undo(thread, j);
        }

        static void Undo(string rw)
        {
            string d = rw + "\\cofanie", a = d + "\\a.txt", b = d + "\\b.txt", nowy = d + "\\x\\y\\nowy.txt";
            Directory.CreateDirectory(d + "\\stary");
            File.WriteAllText(a, "pierwotny");
            File.WriteAllText(b, "pierwotny b");
            File.WriteAllText(d + "\\stary\\w.txt", "w środku");
            ops.EndTurn("U");
            Msg[] steps = {
                Put(a, "zmiana 1"), Put(a, "zmiana druga"), Put(nowy, "nowy"), Put(nowy, "nowy zmieniony"),
                Op("move", b).Set("to", d + "\\c.txt"), Put(d + "\\c.txt", "zmieniony po przeniesieniu"),
                Op("delete", d + "\\stary"), Op("copy", a).Set("to", d + "\\kopia.txt") };
            foreach (Msg s in steps) if (!Ok(Do(s.Set("thread", "U")))) Check("krok przed cofaniem", false);
            Check("w trakcie odpowiedzi nie ma czego cofać", ops.LastChanges("U") == null);
            ops.EndTurn("U");
            ops.EndTurn("U"); // odpowiedź bez zmian nie zasłania poprzedniej
            Check("cofanie: lista zmian", ops.LastChanges("U") != null && ops.LastChanges("U").Describe(3).Split('\n').Length == 5 && ops.LastChanges("inny") == null);
            UndoLast("U");
            Check("cofanie: plik zmieniony dwa razy", File.ReadAllText(a) == "pierwotny");
            Check("cofanie: utworzony plik i foldery znikają", !Directory.Exists(d + "\\x") && !File.Exists(d + "\\kopia.txt"));
            Check("cofanie: przeniesiony i zmieniony", File.Exists(b) && File.ReadAllText(b) == "pierwotny b" && !File.Exists(d + "\\c.txt"));
            Check("cofanie: usunięty folder wraca", File.Exists(d + "\\stary\\w.txt") && File.ReadAllText(d + "\\stary\\w.txt") == "w środku");
            Check("cofanie działa raz", UndoLast("U") == null);

            Do(Put(a, "agent").Set("thread", "U"));
            Do(Put(d + "\\nowszy.txt", "agent").Set("thread", "U"));
            ops.EndTurn("U");
            File.WriteAllText(a, "użytkownik po agencie");
            File.WriteAllText(d + "\\nowszy.txt", "dopisane przez użytkownika");
            UndoLast("U");
            Check("cofanie nie rusza późniejszych zmian", File.ReadAllText(a) == "użytkownik po agencie" && File.Exists(d + "\\nowszy.txt"));

            Do(Put(a, "agent 2").Set("thread", "U"));
            ops.EndTurn("U");
            List<Share> old = ops.Shares;
            ops.Shares = new List<Share>(new Share[] { new Share(rw, false) });
            UndoLast("U");
            Check("cofanie szanuje odebrany dostęp", File.ReadAllText(a) == "agent 2");
            ops.Shares = old;
        }

        /// Ścieżka dla Windows 98 / ME na tyle, na ile da się ją przejść na nowym systemie.
        static void Old9x(string rw)
        {
            OldWindows.Is9x = true;
            OldWindows.Shell9x = "cmd.exe";
            string f = rw + "\\dziewięć.txt";
            Check("98: zapis i nadpisanie", Ok(Do(Put(f, "raz"))) && Ok(Do(Put(f, "dwa"))) && File.ReadAllText(f) == "dwa" && Directory.GetFiles(rw, "*axp*").Length == 0);
            Msg r = Do(Op("run", "").Set("command", "echo wynik"));
            Check("98: wynik polecenia przez plik", Ok(r) && Encoding.ASCII.GetString(r.Bytes("data")).Trim() == "wynik");
            DateTime t0 = DateTime.Now;
            r = Do(Op("run", "").Set("command", "ping -n 30 127.0.0.1").Set("timeout", 1));
            Check("98: limit czasu", r.Num("timedout") == 1 && (DateTime.Now - t0).TotalSeconds < 10);
            Check("98: bez plików tymczasowych", Array.Find(Directory.GetFiles(Path.GetTempPath(), "axp*.*"), delegate(string x) { return Path.GetFileNameWithoutExtension(x).Length == 8; }) == null);
            OldWindows.Is9x = false;
        }

        static void Languages()
        {
            Dictionary<string, string[]> t = L.Load();
            bool ok = t.Count > 150;
            foreach (string[] v in t.Values) foreach (string s in v) if (string.IsNullOrEmpty(s)) ok = false;
            L.Init("de");
            Check("tłumaczenia wbudowane w program", ok && L.T("Anuluj") == "Abbrechen" && L.F("Połączono z {0}", "X") == "Verbunden mit X" && L.T("nieznany napis") == "nieznany napis");
            L.Init("xx");
            Check("nieznany język = angielski", L.T("Anuluj") == "Cancel");
            L.Init("pl");
        }

        static void Servers()
        {
            System.Net.IPAddress ip = System.Net.IPAddress.Parse("10.0.0.5");
            FoundServer f = ClientCore.ParseAnnounce(Proto.Announce + "47800|abc|BIURO", ip);
            Check("ogłoszenie serwera", f != null && f.Id == "abc" && f.Name == "BIURO" && f.Ep.Port == 47800);
            Check("śmieci zamiast ogłoszenia", ClientCore.ParseAnnounce("x", ip) == null && ClientCore.ParseAnnounce(Proto.Announce + "47800", ip) == null
                && ClientCore.ParseAnnounce(Proto.Announce + "0|a|b", ip) == null);
            SavedServer s = SavedServer.Parse("abc|10.0.0.5|ABCD-EFGH-2345|BIURO");
            Check("zapisany serwer", s != null && s.Code == "ABCD-EFGH-2345" && s.ToString() == "abc|10.0.0.5|ABCD-EFGH-2345|BIURO");
        }

        static bool SettingsBlocked()
        {
            List<Share> old = ops.Shares, l = ops.Shares;
            l.Add(new Share(Path.GetDirectoryName(FileOps.Canonical(Ini.Dir)), true));
            ops.Shares = l;
            bool ok = !Ok(Do(Put(Path.Combine(Ini.Dir, "klient.ini"), "zgody=2")));
            ops.Shares = old;
            return ok;
        }

        static void Crypto()
        {
            Check("kod toleruje kreski i małe litery", Proto.NormalizeCode("abcd-efgh 2345") == "ABCDEFGH2345");
            byte[] raw = Encoding.GetEncoding(1250).GetBytes("ąę");
            Encoding e = TextCodec.Detect(raw, 1250);
            Check("wykrywanie cp1250", TextCodec.Decode(raw, e) == "ąę" && TextCodec.Encode("ąę", e).Length == 2);
            bool threw = false;
            try { TextCodec.Encode("日本", e); } catch (IOException) { threw = true; }
            Check("brak znaku w kodowaniu to błąd, nie '?'", threw);
        }

        static int Chat(string root, string[] a)
        {
            answer = a.Length < 5 || a[4] != "nie";
            ClientCore core = new ClientCore();
            ManualResetEvent done = new ManualResetEvent(false), up = new ManualResetEvent(false), opened = new ManualResetEvent(false);
            core.Ops.Shares = new List<Share>(new Share[] { new Share(Path.Combine(root, "rw"), true) });
            core.Ops.Approve = delegate(Turn u, string k, string t) { Console.WriteLine("\n<<ZGODA? " + t.Replace("\r\n", " ") + " => " + answer + ">>"); return answer; };
            core.Ops.TakeScreen = delegate { return Environment.GetEnvironmentVariable("AGENTXP_PULPIT") == null
                ? new Msg("shot").Set("data", FakeScreen()) : FakeDesktop(clicked.X >= 0); };
            core.Ops.Steer = delegate(string th, Msg q)
            {
                Console.WriteLine("\n<<STEROWANIE " + q.Str("action") + " " + q.Num("x") + "," + q.Num("y") + " " + q.Str("keys") + q.Str("text") + ">>");
                if (q.Str("action") == "click") clicked = new System.Drawing.Point((int)q.Num("x") / 2, (int)q.Num("y") / 2);
                if (q.Str("action") == "key" && q.Str("keys").ToLowerInvariant() == "enter") clicked = new System.Drawing.Point(OkButton.X + 1, OkButton.Y + 1);
                return FakeDesktop(clicked.X >= 0);
            };
            core.OnStatus = delegate(string t, bool c) { Console.WriteLine("<<" + t + ">>"); if (c) up.Set(); };
            string thread = null;
            core.OnMessage = delegate(Msg m)
            {
                if (m.Type == "models") Console.WriteLine(m.Str("list"));
                if (m.Type == "opened") { thread = m.Str("thread"); opened.Set(); }
                if (m.Type == "text") Console.Write(m.Str("text"));
                if (m.Type == "done") done.Set();
            };
            foreach (FoundServer f in ClientCore.Discover("", 1500)) Console.WriteLine("<<W sieci: " + f.Name + " " + f.Ep + " " + f.Id + ">>");
            SavedServer sv = new SavedServer();
            sv.Code = a[2];
            core.Start(sv);
            if (!up.WaitOne(15000, false)) { core.Stop(); return 2; }
            core.Send(new Msg("new"));
            opened.WaitOne(5000, false);
            string model = Environment.GetEnvironmentVariable("AGENTXP_MODEL");
            if (!string.IsNullOrEmpty(model)) core.Send(new Msg("model").Set("thread", thread).Set("model", model));
            core.Send(new Msg("chat").Set("thread", thread).Set("text", a[3]));
            if (a.Length > 4 && a[4] == "stop")
            {
                done.WaitOne(12000, false);
                core.Ops.CancelAll();
                core.Send(new Msg("stop").Set("thread", thread));
            }
            bool ok = done.WaitOne(240000, false);
            Console.WriteLine();
            if (clicked.X >= 0) Console.WriteLine(OkButton.Contains(clicked) ? "<<TRAFIŁ W OK>>" : "<<KLIKNIĘTO OBOK: " + clicked + ">>");
            core.Stop();
            return ok ? 0 : 3;
        }
    }
}
