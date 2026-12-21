// Sprawdza, czy Zapora Windows przepuści połączenia ze starych komputerów do serwera.
using System;
using System.IO;

namespace AgentXP
{
    static class Zapora
    {
        const int In = 1, Block = 0, Tcp = 6;

        /// true = zapora na pewno zatrzyma połączenia; false = przepuści albo nie da się tego sprawdzić (np. inna zapora).
        public static bool Blocks(string exe, int port)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
                if (t == null) return false;
                dynamic pol = Activator.CreateInstance(t);
                int profiles = pol.CurrentProfileTypes; // bity: 1 domena, 2 prywatna, 4 publiczna
                bool on = false;
                foreach (int p in new[] { 1, 2, 4 })
                {
                    if ((profiles & p) == 0 || !(bool)pol.FirewallEnabled[p]) continue;
                    if ((bool)pol.BlockAllInboundTraffic[p]) return true; // "blokuj wszystkie połączenia przychodzące"
                    if ((int)pol.DefaultInboundAction[p] == Block) on = true;
                }
                if (!on) return false;
                bool allow = false;
                foreach (dynamic r in pol.Rules)
                {
                    if (!(bool)r.Enabled || (int)r.Direction != In || ((int)r.Profiles & profiles) == 0) continue;
                    string app = r.ApplicationName;
                    bool mine = string.IsNullOrEmpty(app) ? (int)r.Protocol == Tcp && HasPort((string)r.LocalPorts, port) : Same(app, exe);
                    if (!mine) continue;
                    if ((int)r.Action == Block) return true; // reguła blokująca wygrywa z zezwalającą
                    allow = true;
                }
                return !allow;
            }
            catch (Exception) { return false; }
        }

        static bool Same(string a, string b)
        {
            try { return string.Equals(Path.GetFullPath(Environment.ExpandEnvironmentVariables(a)), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
            catch (Exception) { return false; }
        }

        static bool HasPort(string ports, int port)
        {
            if (string.IsNullOrEmpty(ports)) return false;
            foreach (string part in ports.Split(','))
            {
                string[] ab = part.Trim().Split('-');
                int a, b;
                if (ab.Length == 1 && int.TryParse(ab[0], out a) && a == port) return true;
                if (ab.Length == 2 && int.TryParse(ab[0], out a) && int.TryParse(ab[1], out b) && a <= port && port <= b) return true;
            }
            return false;
        }
    }
}
