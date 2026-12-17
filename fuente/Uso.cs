// Para Optimización: lo que gasta cada programa sin que lo uses (por día), lo que molesta en las partidas, memoria que
// no para de crecer y cuánto tarda en arrancar Windows. Lo apunta el monitor; la sección solo lo enseña.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public sealed partial class Nucleo
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    string PrimerPlano() { uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid); return pid == 0 ? null : S.NombreDe((int)pid); }

    // por programa: [0] CPU % × s, [1] MB de disco, [2] MB de red, [3] RAM máx. MB, [4] s en primer plano
    sealed class DiaUso { public double S; public Dictionary<string, double[]> P = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase); }
    readonly SortedDictionary<string, DiaUso> uso = new SortedDictionary<string, DiaUso>(StringComparer.Ordinal); readonly List<object> sesiones = new List<object>(), arranques = new List<object>();
    DateTime muestraT = DateTime.MinValue, ramT = DateTime.MinValue; readonly Dictionary<string, List<double[]>> ramHist = new Dictionary<string, List<double[]>>(StringComparer.OrdinalIgnoreCase);
    sealed class Ses { public string Juego; public DateTime Inicio, Visto, UltCaida; public double S; public Dictionary<string, double[]> P = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase); public List<double> Fps = new List<double>(); public List<object> Caidas = new List<object>(); public Dictionary<string, int> En = new Dictionary<string, int>(); }
    Ses ses;
    sealed class Arr { public DateTime Boot; public DateTime? Logon, Escritorio, Calma; public Dictionary<string, double[]> P = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase); }
    Arr medArr;

    void CargarUso()
    {
        var j = Cargar("optimizacion-uso.json") as Obj;
        if (j != null) foreach (var d in j)
            {
                var o = d.Value as Obj; if (o == null || o.O("p") == null) continue; var u = new DiaUso { S = o.D("s") };
                foreach (var x in o.O("p")) { var l = x.Value as List<object>; if (l == null || l.Count < 5) continue; var a = new double[5]; for (int i = 0; i < 5; i++) a[i] = Json.Num(l[i]) ?? 0; u.P[x.Key] = a; }
                uso[d.Key] = u;
            }
        var s = Cargar("optimizacion-partidas.json") as List<object>; if (s != null) sesiones.AddRange(s);
        s = Cargar("optimizacion-arranques.json") as List<object>; if (s != null) arranques.AddRange(s);
    }
    void GuardarUso()
    {
        while (uso.Count > 14) { string p = null; foreach (var k in uso.Keys) { p = k; break; } uso.Remove(p); }
        var o = new Obj(); foreach (var d in uso)
        {
            var p = new Obj(); foreach (var x in d.Value.P) { var a = x.Value; if (a[0] < 1 && a[1] < 1 && a[2] < 1 && a[4] < 1 && a[3] < 50) continue; p[x.Key] = new[] { Math.Round(a[0], 1), Math.Round(a[1], 1), Math.Round(a[2], 1), Math.Round(a[3]), Math.Round(a[4]) }; }
            o[d.Key] = new Obj("s", Math.Round(d.Value.S), "p", p);
        }
        if (uso.Count > 0) Util.IntentaGuardar(Datos("optimizacion-uso.json"), Json.Texto(o));
    }

    void Muestrear(DateTime t)
    {
        double dt = muestraT == DateTime.MinValue ? 0 : (t - muestraT).TotalSeconds; muestraT = t;
        if (dt <= 0 || dt > 30) return;   // hueco (monitor parado o PC en suspensión): no se cuenta
        if (medArr != null) MuestraArranque(t, dt);
        string fg = PrimerPlano(), k = t.ToString("yyyy-MM-dd"), jn = JuegoNombre; DiaUso dia; if (!uso.TryGetValue(k, out dia)) uso[k] = dia = new DiaUso(); dia.S += dt;
        foreach (var g in grupos)
        {
            double mb = g.Io * dt / 1048576, red = (g.RedB + g.RedS) * dt / 1048576, ram = g.Ram / 1048576;
            double[] a; if (!dia.P.TryGetValue(g.Nombre, out a)) dia.P[g.Nombre] = a = new double[5];
            if (string.Equals(g.Nombre, fg, StringComparison.OrdinalIgnoreCase)) a[4] += dt; else { a[0] += g.Cpu * dt; a[1] += mb; a[2] += red; }
            if (ram > a[3]) a[3] = ram;
        }
        if (Math.Abs((t - ramT).TotalMinutes) >= 10)
        {
            ramT = t; double ms = Util.Ms(t); foreach (var g in grupos) { if (g.Ram < 100 * 1048576.0) continue; List<double[]> l; if (!ramHist.TryGetValue(g.Nombre, out l)) ramHist[g.Nombre] = l = new List<double[]>(); l.Add(new[] { ms, g.Ram / 1048576 }); if (l.Count > 145) l.RemoveAt(0); }
            var fuera = new List<string>(); foreach (var r in ramHist) if (r.Value[r.Value.Count - 1][0] < ms - 86400000) fuera.Add(r.Key); foreach (var f in fuera) ramHist.Remove(f);
        }
        if (jn == null) { if (ses != null) CerrarSesion(); return; }
        if (ses != null && ses.Juego != jn) CerrarSesion(); if (ses == null) ses = new Ses { Juego = jn, Inicio = t, UltCaida = DateTime.MinValue };
        ses.S += dt; ses.Visto = t;
        foreach (var g in grupos) { if (string.Equals(g.Nombre, jn, StringComparison.OrdinalIgnoreCase)) continue; double[] a; if (!ses.P.TryGetValue(g.Nombre, out a)) ses.P[g.Nombre] = a = new double[3]; a[0] += g.Cpu * dt; a[1] += g.Io * dt / 1048576; a[2] += (g.RedB + g.RedS) * dt / 1048576; }
        var f1 = fpsAnt; if (f1 == null || !string.Equals(f1.Nombre, jn, StringComparison.OrdinalIgnoreCase) || !(f1.Fps > 0)) return;
        ses.Fps.Add(Math.Round(f1.Fps, 1)); if (ses.Fps.Count > 3000) ses.Fps.RemoveAt(0); if (ses.Fps.Count < 15) return;
        double med = Mediana(ses.Fps.GetRange(Math.Max(0, ses.Fps.Count - 90), Math.Min(90, ses.Fps.Count))) ?? 0;
        if (f1.Fps >= 0.6 * med || (t - ses.UltCaida).TotalSeconds < 30 || ses.Caidas.Count >= 30) return;
        ses.UltCaida = t; var top = grupos.FindAll(g => !string.Equals(g.Nombre, jn, StringComparison.OrdinalIgnoreCase)); Func<Grupo, double> pe = g => g.Cpu * 4 + g.Io / 1024 / 512 + (g.RedB + g.RedS) / 1024 / 512; top.Sort((a, b) => pe(b).CompareTo(pe(a)));
        var lt = new List<object>(); for (int i = 0; i < 3 && i < top.Count; i++) { var g = top[i]; lt.Add(new Obj("nombre", g.Nombre, "cpu", Math.Round(g.Cpu, 1), "ioKB", Math.Round(g.Io / 1024), "redKB", Math.Round((g.RedB + g.RedS) / 1024, 1))); int n; ses.En.TryGetValue(g.Nombre, out n); ses.En[g.Nombre] = n + 1; }
        ses.Caidas.Add(new Obj("t", Util.Ms(t), "fps", Math.Round(f1.Fps), "mediana", Math.Round(med), "top", lt));
    }
    Candidato fpsAnt { get { return fpsUlt; } }
    static double? Mediana(List<double> l) { if (l.Count == 0) return null; var o = l.ToArray(); Array.Sort(o); return o[o.Length / 2]; }
    void CerrarSesion()
    {
        var s = ses; ses = null; if (s == null || s.S < 120) return;
        var l = new List<KeyValuePair<string, double[]>>(s.P); Func<double[], double> pe = v => v[0] / s.S * 4 + v[1] / 50 + v[2] / 50; l.Sort((a, b) => pe(b.Value).CompareTo(pe(a.Value)));
        var c = new List<object>(); for (int i = 0; i < 8 && i < l.Count; i++) { int n; s.En.TryGetValue(l[i].Key, out n); var v = l[i].Value; c.Add(new Obj("nombre", l[i].Key, "cpu", Math.Round(v[0] / s.S, 1), "discoMB", Math.Round(v[1]), "redMB", Math.Round(v[2]), "enCaidas", n)); }
        sesiones.Insert(0, new Obj("juego", s.Juego, "inicio", Util.Ms(s.Inicio), "fin", Util.Ms(s.Visto), "durS", (int)s.S, "fps", Mediana(s.Fps), "caidas", s.Caidas, "culpables", c)); if (sesiones.Count > 40) sesiones.RemoveRange(40, sesiones.Count - 40);
        Util.IntentaGuardar(Datos("optimizacion-partidas.json"), Json.Texto(sesiones));
    }

    // los que más gastan sin que los uses
    Obj ResumenUso(int dias)
    {
        var suma = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase); double s = 0;
        for (int i = 0; i < dias; i++) { DiaUso d; if (!uso.TryGetValue(DateTime.Now.AddDays(-i).ToString("yyyy-MM-dd"), out d)) continue; s += d.S; foreach (var kv in d.P) { double[] a; if (!suma.TryGetValue(kv.Key, out a)) suma[kv.Key] = a = new double[5]; for (int k = 0; k < 5; k++) if (k == 3) a[3] = Math.Max(a[3], kv.Value[3]); else a[k] += kv.Value[k]; } }
        var l = new List<object>(); if (s <= 0) return new Obj("horas", 0, "procs", l);
        foreach (var kv in suma) { var a = kv.Value; double cpu = Math.Round(a[0] / s, 2), di = Math.Round(a[1]), re = Math.Round(a[2]); if (cpu >= 0.05 || di >= 50 || re >= 50) l.Add(new Obj("n", kv.Key, "cpu", cpu, "disco", di, "red", re, "ram", Math.Round(a[3]), "fg", Math.Round(a[4] / 60))); }
        Func<object, double> pe = x => { var o = (Obj)x; return o.D("cpu") * 10 + o.D("disco") / 200 + o.D("red") / 200; }; l.Sort((a, b) => pe(b).CompareTo(pe(a))); if (l.Count > 25) l.RemoveRange(25, l.Count - 25);
        return new Obj("horas", Math.Round(s / 3600, 1), "procs", l);
    }
    List<object> Fugas()
    {
        var r = new List<object>();
        foreach (var kv in ramHist)
        {
            var l = kv.Value; if (l.Count < 25) continue; double ini = l[0][1], fin = l[l.Count - 1][1]; int sube = 0; for (int i = 1; i < l.Count; i++) if (l[i][1] >= l[i - 1][1] - 20) sube++;   // al menos 4 h de datos
            if (fin >= 800 && fin >= 2 * ini && fin - ini >= 500 && sube >= 0.8 * (l.Count - 1)) r.Add(new Obj("nombre", kv.Key, "desdeMB", Math.Round(ini), "ahoraMB", Math.Round(fin), "horas", Math.Round((l[l.Count - 1][0] - l[0][0]) / 3600000, 1)));
        }
        return r;
    }
    // lo llama el hilo de medida (el mismo que cambia estas listas)
    public Obj MedidasOpt() { return new Obj("usoHoy", ResumenUso(1), "usoSemana", ResumenUso(7), "fugas", Fugas(), "ramMirada", ramHist.Count > 0, "partidas", sesiones, "arranques", arranques, "midiendo", medArr != null); }

    // ---- arranque de Windows: desde el inicio de sesión hasta el escritorio y hasta que el procesador se calma (20 s por debajo del 12 %) ----
    void EmpezarArranque()
    {
        if (Sistema.EncendidoS > 1200) return; var boot = Sistema.Arranque; double tb = Util.Ms(boot); foreach (var x in arranques) { var o = x as Obj; if (o != null && Math.Abs(o.D("t") - tb) < 120000) return; }
        var a = new Arr { Boot = boot };
        try
        {
            string q = "*[System[Provider[@Name='Microsoft-Windows-Winlogon'] and EventID=7001 and TimeCreated[@SystemTime>='" + boot.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.000Z") + "']]]";
            using (var r = new System.Diagnostics.Eventing.Reader.EventLogReader(new System.Diagnostics.Eventing.Reader.EventLogQuery("System", System.Diagnostics.Eventing.Reader.PathType.LogName, q) { ReverseDirection = true })) using (var e = r.ReadEvent()) if (e != null) a.Logon = e.TimeCreated;
        }
        catch { }
        foreach (var p in S.Procesos) if (p.Nombre.Equals("explorer", StringComparison.OrdinalIgnoreCase) && p.Crea > 0) { var f = DateTime.FromFileTime(p.Crea); if (f > boot && (a.Escritorio == null || f < a.Escritorio)) a.Escritorio = f; }
        medArr = a;
    }
    void MuestraArranque(DateTime t, double dt)
    {
        var a = medArr; double total = 0; foreach (var g in grupos) { total += g.Cpu; double[] v; if (!a.P.TryGetValue(g.Nombre, out v)) a.P[g.Nombre] = v = new double[2]; v[0] += g.Cpu * Sistema.Nucleos * dt / 100; v[1] += g.Io * dt / 1048576; }
        if (total < 12) { if (a.Calma == null) a.Calma = t; else if ((t - a.Calma.Value).TotalSeconds >= 20) { TerminarArranque(a.Calma); return; } } else a.Calma = null;
        if ((t - a.Boot).TotalMinutes > 25) TerminarArranque(null);
    }
    void TerminarArranque(DateTime? listo)
    {
        var a = medArr; medArr = null; var bas = a.Logon ?? a.Boot; var l = new List<KeyValuePair<string, double[]>>(a.P); l.Sort((x, y) => (y.Value[0] + y.Value[1] / 20).CompareTo(x.Value[0] + x.Value[1] / 20)); var c = new List<object>(); for (int i = 0; i < 10 && i < l.Count; i++) c.Add(new Obj("nombre", l[i].Key, "cpuS", Math.Round(l[i].Value[0], 1), "discoMB", Math.Round(l[i].Value[1])));
        arranques.Insert(0, new Obj("t", Util.Ms(a.Boot), "logon", a.Logon == null ? null : (object)Util.Ms(a.Logon.Value), "escritorio", a.Escritorio != null && a.Logon != null ? (object)Math.Round((a.Escritorio.Value - a.Logon.Value).TotalSeconds, 1) : null, "listo", listo == null ? null : (object)Math.Round((listo.Value - bas).TotalSeconds, 1), "culpables", c));
        if (arranques.Count > 30) arranques.RemoveRange(30, arranques.Count - 30); Util.IntentaGuardar(Datos("optimizacion-arranques.json"), Json.Texto(arranques));
    }
}
