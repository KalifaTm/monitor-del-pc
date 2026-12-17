// Sonda de red: ping a internet, al router y al servidor del juego. Calcula pérdidas, jitter y picos de los últimos
// minutos y detecta los cortes (y si son de la red de casa o del proveedor). Cada segundo con la ventana abierta o
// jugando; cada 2 s si no, y entonces el router solo se prueba cuando internet falla.
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;

public sealed class Sonda
{
    sealed class Objetivo
    {
        public string Ip; public int Puerto, Env, Perd; readonly int[] m = new int[300]; int n, i;
        public Objetivo(string ip) { Ip = ip; }
        public void Pon(int v) { m[i] = v; i = (i + 1) % 300; if (n < 300) n++; Env++; if (v < 0) Perd++; }
        public Obj Resumen()
        {
            if (n == 0) return null;
            var a = new int[n]; for (int k = 0; k < n; k++) a[k] = m[(i - n + k + 300) % 300];
            var ok = new List<int>(n); foreach (int v in a) if (v >= 0) ok.Add(v);
            var r = new Obj("ip", Ip, "puerto", Puerto > 0 ? (object)Puerto : null, "ultimo", a[n - 1] >= 0 ? (object)a[n - 1] : null, "n", n, "perdidas", Math.Round((n - ok.Count) * 100.0 / n, 1), "env", Env, "perd", Perd);
            if (ok.Count > 0)
            {
                double s = 0; foreach (int v in ok) s += v;
                ok.Sort(); double med = ok[ok.Count / 2];
                r["media"] = Math.Round(s / ok.Count, 1); r["p95"] = ok[Math.Min(ok.Count - 1, (int)Math.Floor(ok.Count * 0.95))]; r["max"] = ok[ok.Count - 1];
                // jitter: variación media entre pings seguidos (lo que se nota como tirones)
                double d = 0; int nd = 0; for (int k = 1; k < n; k++) if (a[k] >= 0 && a[k - 1] >= 0) { d += Math.Abs(a[k] - a[k - 1]); nd++; }
                r["jitter"] = nd > 0 ? (object)Math.Round(d / nd, 1) : null;
                // picos: pings muy por encima de lo normal
                double u = Math.Max(med * 2.5, med + 40); int pic = 0; foreach (int v in ok) if (v > u) pic++;
                r["picos"] = pic;
            }
            return r;
        }
    }
    [DllImport("iphlpapi.dll")] static extern uint GetExtendedTcpTable(IntPtr t, ref int tam, bool orden, int af, int clase, int res);
    readonly Ping ping = new Ping(); readonly byte[] dat = new byte[32]; readonly AutoResetEvent despierta = new AutoResetEvent(false);
    Objetivo router = new Objetivo(null), internet = new Objetivo("1.1.1.1"), juego = new Objetivo(null);
    readonly string arch; readonly List<object> cortes = new List<object>(); public volatile string CortesJson = "[]";
    public volatile Obj Ultimo; public volatile int CortesN; readonly Nucleo M;
    public Func<string, int, int> Prueba;   // solo para las pruebas automáticas: sustituye al ping
    public Sonda(Nucleo m)
    {
        M = m; arch = m.Datos("red-cortes.json");
        try { var l = Json.Leer(Util.Leer(arch)) as List<object>; if (l != null) cortes.AddRange(l); } catch { }
        CortesJson = Json.Texto(cortes);
    }
    int Medir(Objetivo o, int espera)
    {
        int v = -1;
        if (Prueba != null) v = Prueba(o.Ip, espera);
        else try { var r = ping.Send(o.Ip, espera, dat); if (r.Status == IPStatus.Success) v = (int)r.RoundtripTime; } catch { }
        o.Pon(v); return v;
    }
    // servidor del juego: la conexión TCP de ese proceso (sin web ni la red local de Windows)
    static bool Buscar(HashSet<int> pids, out string ip, out int puerto)
    {
        ip = null; puerto = 0; var n = new Dictionary<string, int>(); string mejor = null; int max = 0;
        foreach (int af in new[] { 2, 23 })
        {
            int tam = 0; GetExtendedTcpTable(IntPtr.Zero, ref tam, false, af, 5, 0); if (tam <= 0) continue;
            tam += 4096; IntPtr b = Marshal.AllocHGlobal(tam);
            try
            {
                if (GetExtendedTcpTable(b, ref tam, false, af, 5, 0) != 0) continue;
                int filas = Marshal.ReadInt32(b), paso = af == 2 ? 24 : 56;
                for (int i = 0; i < filas; i++)
                {
                    int f = 4 + i * paso, est = Marshal.ReadInt32(b, f + (af == 2 ? 0 : 48)), pid = Marshal.ReadInt32(b, f + (af == 2 ? 20 : 52));
                    if (est != 5 || !pids.Contains(pid)) continue;
                    int pr = Marshal.ReadInt32(b, f + (af == 2 ? 16 : 44)); pr = ((pr & 0xFF) << 8) | ((pr >> 8) & 0xFF);
                    if (pr == 80 || pr == 443 || pr == 53 || pr == 5228 || pr == 5222) continue;
                    var d = new byte[af == 2 ? 4 : 16]; Marshal.Copy(b + f + (af == 2 ? 12 : 24), d, 0, d.Length); var dir = new IPAddress(d);
                    if (dir.IsIPv4MappedToIPv6) dir = dir.MapToIPv4();
                    if (IPAddress.IsLoopback(dir) || dir.Equals(IPAddress.Any) || dir.Equals(IPAddress.IPv6Any)) continue;
                    string k = dir + "|" + pr; int c; n.TryGetValue(k, out c); n[k] = ++c; if (c > max) { max = c; mejor = k; }
                }
            }
            finally { Marshal.FreeHGlobal(b); }
        }
        if (mejor == null) return false;
        int q = mejor.LastIndexOf('|'); ip = mejor.Substring(0, q); puerto = int.Parse(mejor.Substring(q + 1)); return true;
    }
    public void Despertar() { despierta.Set(); }

    int fallos, buenos, cn, cr; DateTime? ini; string cj, nj; DateTime ultBusca = DateTime.MinValue;
    public void Vuelta(DateTime t0, bool atento)
    {
        string pu = M.Puerta; if (pu != null && router.Ip != pu) router = new Objetivo(pu);
        atento |= fallos > 0 || ini != null;
        int vI = Medir(internet, 1000); int? vR = null; if (router.Ip != null && (atento || vI < 0)) vR = Medir(router, 500);
        string j = M.JuegoNombre; if (j != nj) { nj = j; juego = new Objetivo(null); ultBusca = DateTime.MinValue; }
        if (nj != null && (t0 - ultBusca).TotalSeconds >= 15)
        {
            ultBusca = t0; string ip; int pt;
            if (Buscar(M.PidsDe(nj), out ip, out pt) && (ip != juego.Ip || pt != juego.Puerto)) juego = new Objetivo(ip) { Puerto = pt };
        }
        if (juego.Ip != null) Medir(juego, 1000);
        // cortes: 3 pings seguidos perdidos a internet abren un corte; 2 buenos lo cierran
        if (vI < 0) { fallos++; buenos = 0; } else { buenos++; fallos = 0; }
        if (ini == null && fallos >= 3) { ini = t0.AddSeconds(-2); cn = cr = 0; cj = nj; }
        if (ini != null)
        {
            cn++; if (vR != null && vR < 0) cr++;
            if (buenos >= 2)
            {
                var fin = t0.AddSeconds(-1); int dur = Math.Max(1, (int)Math.Round((fin - ini.Value).TotalSeconds)); bool local = router.Ip != null && cr >= Math.Max(1, cn / 2.0);
                cortes.Insert(0, new Obj("inicio", Util.Ms(ini.Value), "fin", Util.Ms(fin), "durS", dur, "tipo", local ? "local" : "internet", "juego", cj));
                if (cortes.Count > 300) cortes.RemoveRange(300, cortes.Count - 300);
                CortesN++; CortesJson = Json.Texto(cortes); Util.IntentaGuardar(arch, CortesJson);
                M.Avisar("corteRed", "Corte de internet de " + dur + " s (" + ini.Value.ToString("HH:mm:ss") + "): " + (local ? "tampoco respondía el router: fallo de la red de casa (wifi, cable o el router)" : "el router sí respondía: fallo del proveedor de internet") + ".");
                ini = null;
            }
        }
        Ultimo = new Obj("router", router.Resumen(), "internet", internet.Resumen(), "juego", juego.Ip != null ? juego.Resumen() : null, "juegoNombre", nj, "enCorte", ini != null, "cortesN", CortesN, "t", Util.Ms(t0));
    }
    public void Bucle()
    {
        while (M.Seguir)
        {
            var t0 = DateTime.Now; bool atento = M.Visible || M.JuegoNombre != null;
            try { Vuelta(t0, atento); } catch (Exception e) { M.Anota("sonda: " + e.Message); Thread.Sleep(2000); }
            int espera = (atento || fallos > 0 || ini != null ? 1000 : 2000) - (int)(DateTime.Now - t0).TotalMilliseconds;
            if (espera > 0) despierta.WaitOne(Math.Min(espera, 2000));
        }
    }
}
