// Połączenie klienta z serwerem: wyszukiwanie w sieci, ponawianie, odbiór komunikatów.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace AgentXP
{
    public delegate void StatusHandler(string text, bool connected);
    public delegate void MsgHandler(Msg m);

    /// Serwer, z którym ten komputer był łączony. Id jest puste, dopóki nie uda się pierwsze połączenie.
    public class SavedServer
    {
        public string Id = "", Address = "", Code = "", Name = "";

        public static SavedServer Parse(string s)
        {
            string[] p = s.Split(new char[] { '|' }, 4);
            SavedServer r = new SavedServer();
            if (p.Length != 4) return null;
            r.Id = p[0]; r.Address = p[1]; r.Code = p[2]; r.Name = p[3];
            return r;
        }

        public override string ToString() { return Id + "|" + Address + "|" + Code + "|" + Name; }
    }

    /// Serwer, który odezwał się w sieci.
    public class FoundServer
    {
        public string Id = "", Name = "";
        public IPEndPoint Ep;
    }

    public class ClientCore
    {
        public readonly FileOps Ops = new FileOps();
        public StatusHandler OnStatus;
        public MsgHandler OnMessage;

        volatile Channel ch;
        volatile int run;      // numer bieżącego uruchomienia pętli; zmiana = stare wątki kończą pracę
        readonly AutoResetEvent wake = new AutoResetEvent(false);

        public bool Connected { get { return ch != null; } }

        public void Start(SavedServer s)
        {
            Stop();
            int me = run;
            string id = s.Id, code = s.Code, address = s.Address, name = s.Name == "" ? s.Address : s.Name;
            Thread t = new Thread(delegate() { Loop(me, id, code, address, name); });
            t.IsBackground = true;
            t.Start();
        }

        public void Stop()
        {
            run++;
            wake.Set();
            Channel c = ch;
            ch = null;
            if (c != null) c.Close();
            Ops.CancelAll();
        }

        public bool Send(Msg m)
        {
            Channel c = ch;
            if (c == null) return false;
            try { c.Send(m); return true; }
            catch { c.Close(); return false; }
        }

        public void SendInfo() { Send(Info("info")); }

        Msg Info(string type)
        {
            StringBuilder sb = new StringBuilder();
            foreach (Share s in Ops.Shares) sb.Append(s.Write ? "rw|" : "ro|").Append(s.Path).Append('\n');
            return new Msg(type).Set("proto", Proto.Version).Set("app", App.Version).Set("name", Environment.MachineName).Set("user", Environment.UserName)
                .Set("os", OsName()).Set("ansi", FileOps.Ansi).Set("oem", FileOps.Oem).Set("shares", sb.ToString());
        }

        static string OsName()
        {
            OperatingSystem o = Environment.OSVersion;
            string n = "Windows";
            int v = o.Version.Major * 10 + o.Version.Minor;
            if (v == 50) n = "Windows 2000";
            else if (v == 51) n = "Windows XP";
            else if (v == 52) n = "Windows XP x64 / Server 2003";
            else if (v == 60) n = "Windows Vista";
            else if (v == 61) n = "Windows 7";
            return n + " (" + o.VersionString + ")";
        }

        void Status(int me, string t, bool c) { if (me == run && OnStatus != null) OnStatus(t, c); }

        void Loop(int me, string id, string code, string address, string name)
        {
            byte[] psk = Proto.KeyFromCode(code);
            while (me == run)
            {
                string problem = null;
                List<IPEndPoint> targets = new List<IPEndPoint>();
                try
                {
                    Status(me, "Łączenie" + (name == "" ? "" : " z " + name) + "...", false);
                    // Najpierw pytamy sieć, bo adres znanego serwera mógł się zmienić.
                    if (id != "" || address == "")
                        foreach (FoundServer f in Discover(id, 2000))
                            if (id == "" || f.Id == id) targets.Add(f.Ep);
                    if (targets.Count == 0 && address != "")
                        foreach (IPAddress a in Dns.GetHostAddresses(address))
                            if (a.AddressFamily == AddressFamily.InterNetwork) targets.Add(new IPEndPoint(a, Proto.Port));
                    if (targets.Count == 0) problem = "Nie znaleziono serwera w sieci.";
                }
                catch (Exception e) { problem = e.Message; }

                foreach (IPEndPoint ep in targets)
                {
                    if (me != run) return;
                    problem = Session(me, ep, psk);
                }
                if (me != run) return;
                Status(me, (problem ?? "Rozłączono.") + (problem == BadCode ? " Kliknij Serwery... i wpisz go jeszcze raz." : " Ponawiam..."), false);
                wake.WaitOne(problem == BadCode || problem == NeedsUpdate ? 30000 : 5000, false);
            }
        }

        const string NeedsUpdate = "Ten program jest starszy niż serwer i trzeba go zaktualizować.";
        const string BadCode = "Zły kod parowania.";

        /// Zwraca opis powodu zakończenia.
        string Session(int me, IPEndPoint ep, byte[] psk)
        {
            TcpClient tcp = new TcpClient();
            Channel c = null;
            bool greeted = false;
            try
            {
                IAsyncResult ar = tcp.BeginConnect(ep.Address, ep.Port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(5000, false)) return "Brak odpowiedzi z " + ep.Address + " (zapora?).";
                tcp.EndConnect(ar);
                c = Proto.Handshake(tcp, psk, false);
                greeted = true;
                c.Send(Info("hello"));
                Msg hello = c.Receive();
                greeted = false;
                if (hello.Type != "hello") return "Nieoczekiwana odpowiedź serwera.";
                if (hello.Num("proto") != Proto.Version)
                {
                    if (!App.Newer(hello.Str("app"), App.Version)) return "Serwer ma starszą wersję programu. Zaktualizuj go.";
                    try
                    {
                        Msg u = c.Receive();
                        if (u.Type == "update" && me == run && OnMessage != null) OnMessage(u);
                    }
                    catch (IOException) { } // serwer nie ma programu dla klienta
                    return NeedsUpdate;
                }
                hello.Set("address", ep.Address.ToString());
                c.SetReadTimeout(Proto.ReadTimeoutMs);
                if (me != run) return null;
                ch = c;
                Status(me, "Połączono z " + hello.Str("name"), true);
                if (OnMessage != null) OnMessage(hello);
                while (me == run)
                {
                    Msg m = c.Receive();
                    if (me != run) return null;
                    if (m.Type == "ping") c.Send(new Msg("pong"));
                    else if (m.Type == "req") Work(c, m);
                                        else
                    {
                        // Od razu tutaj, żeby zgoda na zapisy nie przeszła na następną odpowiedź.
                        if (m.Type == "done" || m.Type == "cancel") Ops.EndTurn(m.Str("thread"));
                        if (OnMessage != null) OnMessage(m);
                    }
                }
                return null;
            }
            catch (CryptographicException) { return BadCode; }
            catch (Exception e) { return greeted ? BadCode : e.Message; }
            finally
            {
                if (ch == c) ch = null;
                if (c != null) c.Close(); else tcp.Close();
                if (me == run) Ops.CancelAll();
            }
        }

        void Work(Channel c, Msg q)
        {
            Thread t = new Thread(delegate()
            {
                Msg r = Ops.Execute(q);
                try { c.Send(r); } catch { c.Close(); }
            });
            t.IsBackground = true;
            t.Start();
        }

        /// Pyta całą sieć lokalną, jakie serwery działają. Z podanym id kończy, gdy tylko ten serwer się odezwie.
        public static List<FoundServer> Discover(string id, int ms)
        {
            List<FoundServer> found = new List<FoundServer>();
            using (UdpClient u = new UdpClient(new IPEndPoint(IPAddress.Any, 0)))
            {
                u.EnableBroadcast = true;
                byte[] q = Encoding.ASCII.GetBytes(Proto.Discover);
                foreach (IPAddress a in Broadcasts())
                    try { u.Send(q, q.Length, new IPEndPoint(a, Proto.Port)); } catch (SocketException) { }
                DateTime end = DateTime.Now.AddMilliseconds(ms);
                while (true)
                {
                    int left = (int)(end - DateTime.Now).TotalMilliseconds;
                    if (left <= 0) break;
                    u.Client.ReceiveTimeout = left;
                    IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
                    try
                    {
                        string s = Encoding.UTF8.GetString(u.Receive(ref from));
                        FoundServer f = ParseAnnounce(s, from.Address);
                        if (f == null) continue;
                        bool known = false; // serwer z kilkoma kartami sieciowymi odpowiada kilka razy
                        foreach (FoundServer x in found) if (x.Id == f.Id) known = true;
                        if (!known) found.Add(f);
                        if (id != "" && f.Id == id) break;
                    }
                    catch (SocketException e)
                    {
                        if (e.SocketErrorCode == SocketError.TimedOut) break;
                    }
                }
            }
            return found;
        }

        public static FoundServer ParseAnnounce(string s, IPAddress from)
        {
            if (!s.StartsWith(Proto.Announce, StringComparison.Ordinal)) return null;
            string[] p = s.Substring(Proto.Announce.Length).Split('|');
            int port;
            if (p.Length != 3 || p[1] == "" || !int.TryParse(p[0], out port) || port < 1 || port > 65535) return null;
            FoundServer f = new FoundServer();
            f.Id = p[1];
            f.Name = p[2].Length > 64 ? p[2].Substring(0, 64) : p[2];
            f.Ep = new IPEndPoint(from, port);
            return f;
        }

        /// Adresy rozgłoszeniowe wszystkich kart sieciowych.
        static List<IPAddress> Broadcasts()
        {
            List<IPAddress> r = new List<IPAddress>();
            r.Add(IPAddress.Broadcast);
            r.Add(IPAddress.Loopback);
            try
            {
                foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != OperationalStatus.Up) continue;
                    foreach (UnicastIPAddressInformation u in n.GetIPProperties().UnicastAddresses)
                    {
                        if (u.Address.AddressFamily != AddressFamily.InterNetwork || u.IPv4Mask == null) continue;
                        byte[] a = u.Address.GetAddressBytes(), m = u.IPv4Mask.GetAddressBytes();
                        for (int i = 0; i < 4; i++) a[i] |= (byte)~m[i];
                        IPAddress b = new IPAddress(a);
                        if (!r.Contains(b)) r.Add(b);
                    }
                }
            }
            catch (Exception) { } // sama ogólna rozgłoszeniowa zwykle wystarczy
            return r;
        }
    }
}
