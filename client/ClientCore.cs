// Połączenie klienta z serwerem: wyszukiwanie w sieci, ponawianie, odbiór komunikatów.
using System;
using System.Collections.Generic;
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

    public class ClientCore
    {
        public readonly FileOps Ops = new FileOps();
        public StatusHandler OnStatus;
        public MsgHandler OnMessage;

        volatile Channel ch;
        volatile int run;      // numer bieżącego uruchomienia pętli; zmiana = stare wątki kończą pracę
        readonly AutoResetEvent wake = new AutoResetEvent(false);

        public bool Connected { get { return ch != null; } }

        public void Start(string code, string address)
        {
            Stop();
            int me = run;
            Thread t = new Thread(delegate() { Loop(me, code, address); });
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
            return new Msg(type).Set("name", Environment.MachineName).Set("user", Environment.UserName)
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

        void Loop(int me, string code, string address)
        {
            byte[] psk = Proto.KeyFromCode(code);
            while (me == run)
            {
                string problem = null;
                List<IPEndPoint> targets = new List<IPEndPoint>();
                try
                {
                    if (address != "")
                    {
                        Status(me, "Łączenie z " + address + "...", false);
                        foreach (IPAddress a in Dns.GetHostAddresses(address))
                            if (a.AddressFamily == AddressFamily.InterNetwork) targets.Add(new IPEndPoint(a, Proto.Port));
                    }
                    else
                    {
                        Status(me, "Szukam komputera z Windows 11 w sieci...", false);
                        targets = Discover();
                        if (targets.Count == 0)
                            problem = "Nie znaleziono serwera. Sprawdź, czy działa, albo wpisz jego adres IP.";
                    }
                }
                catch (Exception e) { problem = e.Message; }

                foreach (IPEndPoint ep in targets)
                {
                    if (me != run) return;
                    problem = Session(me, ep, psk);
                }
                if (me != run) return;
                Status(me, (problem ?? "Rozłączono.") + " Ponawiam...", false);
                wake.WaitOne(5000, false);
            }
        }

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
                c.SetReadTimeout(Proto.ReadTimeoutMs);
                if (me != run) return null;
                ch = c;
                Status(me, "Połączono z " + hello.Str("name"), true);
                if (OnMessage != null) OnMessage(hello);
                while (me == run)
                {
                    Msg m = c.Receive();
                    if (m.Type == "ping") c.Send(new Msg("pong"));
                    else if (m.Type == "req") Work(c, m);
                    else if (m.Type == "cancel") Ops.CancelAll();
                    else if (OnMessage != null) OnMessage(m);
                }
                return null;
            }
            catch (CryptographicException) { return "Zły kod parowania."; }
            catch (Exception e) { return greeted ? "Serwer odrzucił połączenie: zły kod parowania." : e.Message; }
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

        static List<IPEndPoint> Discover()
        {
            List<IPEndPoint> found = new List<IPEndPoint>();
            using (UdpClient u = new UdpClient(new IPEndPoint(IPAddress.Any, 0)))
            {
                u.EnableBroadcast = true;
                byte[] q = Encoding.ASCII.GetBytes(Proto.Discover);
                foreach (IPAddress a in Broadcasts())
                    try { u.Send(q, q.Length, new IPEndPoint(a, Proto.Port)); } catch (SocketException) { }
                DateTime end = DateTime.Now.AddSeconds(2);
                while (true)
                {
                    int left = (int)(end - DateTime.Now).TotalMilliseconds;
                    if (left <= 0) break;
                    u.Client.ReceiveTimeout = left;
                    IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
                    try
                    {
                        string s = Encoding.UTF8.GetString(u.Receive(ref from));
                        int port;
                        if (!s.StartsWith(Proto.Announce) || !int.TryParse(s.Substring(Proto.Announce.Length), out port)) continue;
                        IPEndPoint ep = new IPEndPoint(from.Address, port);
                        if (!found.Contains(ep)) found.Add(ep);
                        end = DateTime.Now.AddMilliseconds(400); // krótka chwila na ewentualne inne serwery
                    }
                    catch (SocketException e)
                    {
                        if (e.SocketErrorCode == SocketError.TimedOut) break;
                    }
                }
            }
            return found;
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
