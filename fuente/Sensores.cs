// Temperaturas, ventiladores, vatios y voltajes con LibreHardwareMonitorLib (herramientas\lhm), cargada en tiempo de
// ejecución: si no está, o el monitor no es administrador, el resto funciona igual.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;

public sealed class Sensores
{
    sealed class S { public string Id, Texto, Tipo, Hw; public double Valor; }
    object pc; PropertyInfo pHard, pSub, pSens, pTipoH, pNomH, pNomS, pIdS, pTipoS, pValS; MethodInfo mUpd; DateTime webEspera = DateTime.MinValue;
    readonly Dictionary<object, DateTime> ult = new Dictionary<object, DateTime>(); readonly Dictionary<object, string[]> ficha = new Dictionary<object, string[]>();
    public string Error = "", Fuente = "ninguna"; public readonly Dictionary<string, double> RpmMax = new Dictionary<string, double>();
    public List<Obj> Temps = new List<Obj>(), Vent = new List<Obj>(), Salud = new List<Obj>(); public double? CpuW, Vcore; public bool Ok;
    public Obj Gpu; public volatile string GpuPref;   // la gráfica principal (GpuPref: su nombre, si se sabe)
    public bool Integrada { get { return pc != null; } }

    public bool Abrir(string dir)
    {
        string dll = Path.Combine(dir ?? "", "LibreHardwareMonitorLib.dll");
        if (!File.Exists(dll)) { Error = "falta " + dll; return false; }
        AppDomain.CurrentDomain.AssemblyResolve += (o, e) =>
        {
            try { string f = Path.Combine(dir, new AssemblyName(e.Name).Name + ".dll"); return File.Exists(f) ? Assembly.UnsafeLoadFrom(f) : null; } catch { return null; }
        };
        try
        {
            var a = Assembly.UnsafeLoadFrom(dll); var t = a.GetType("LibreHardwareMonitor.Hardware.Computer", true); var c = Activator.CreateInstance(t);
            foreach (var n in new[] { "Cpu", "Gpu", "Memory", "Motherboard", "Storage", "Controller" }) { var p = t.GetProperty("Is" + n + "Enabled"); if (p != null) p.SetValue(c, true, null); }
            t.GetMethod("Open", Type.EmptyTypes).Invoke(c, null);
            Type ih = a.GetType("LibreHardwareMonitor.Hardware.IHardware", true), si = a.GetType("LibreHardwareMonitor.Hardware.ISensor", true);
            pHard = t.GetProperty("Hardware"); pSub = ih.GetProperty("SubHardware"); pSens = ih.GetProperty("Sensors"); pTipoH = ih.GetProperty("HardwareType"); pNomH = ih.GetProperty("Name"); mUpd = ih.GetMethod("Update");
            pNomS = si.GetProperty("Name"); pIdS = si.GetProperty("Identifier"); pTipoS = si.GetProperty("SensorType"); pValS = si.GetProperty("Value");
            pc = c; Error = ""; return true;
        }
        catch (Exception e) { while (e.InnerException != null) e = e.InnerException; Error = e.Message; return false; }
    }
    public void Cerrar() { var c = pc; pc = null; if (c != null) try { c.GetType().GetMethod("Close").Invoke(c, null); } catch { } }

    static string Tipo(string id)
    {
        if (id.StartsWith("/amdcpu") || id.StartsWith("/intelcpu")) return "cpu";
        if (id.StartsWith("/lpc")) return "placa";
        if (id.StartsWith("/gpu")) return "gpu";
        if (id.StartsWith("/memory") || id.StartsWith("/ram") || id.StartsWith("/dimm")) return "ram";
        foreach (var d in new[] { "/nvme", "/hdd", "/ata", "/ssd", "/scsi" }) if (id.StartsWith(d)) return "disco";
        return "otro";
    }
    // lo lento se actualiza menos: los discos leen SMART (despierta a los mecánicos) y la NVIDIA ya da lo principal por NVML
    void Recorre(object h, List<S> l, bool atento)
    {
        string[] f; if (!ficha.TryGetValue(h, out f)) ficha[h] = f = new[] { pTipoH.GetValue(h, null).ToString(), "" + pNomH.GetValue(h, null) };
        int cada = f[0] == "Storage" ? (atento ? 60 : 1800) : f[0].StartsWith("Gpu") ? (f[0] == "GpuNvidia" ? (atento ? 8 : 20) : atento ? 0 : 9) : f[0] == "Memory" ? (atento ? 8 : 30) : 0;
        DateTime u; var ah = DateTime.UtcNow;
        if (cada == 0 || !ult.TryGetValue(h, out u) || (ah - u).TotalSeconds >= cada) { mUpd.Invoke(h, null); ult[h] = ah; }
        foreach (var s in (IEnumerable)pSens.GetValue(h, null))
        {
            var v = pValS.GetValue(s, null); if (v == null) continue;
            double x = (float)v; if (double.IsNaN(x) || double.IsInfinity(x)) continue;
            string[] q; if (!ficha.TryGetValue(s, out q)) ficha[s] = q = new[] { pIdS.GetValue(s, null).ToString(), pTipoS.GetValue(s, null).ToString() };
            l.Add(new S { Id = q[0], Tipo = q[1], Texto = "" + pNomS.GetValue(s, null), Valor = x, Hw = f[1] });
        }
        foreach (var s in (IEnumerable)pSub.GetValue(h, null)) Recorre(s, l, atento);
    }
    static void Web(Obj n, string padre, string abuelo, List<S> l, int nivel)
    {
        if (n == null || nivel > 20) return;
        string id = n.S("SensorId");
        if (!string.IsNullOrEmpty(id))
        {
            var m = Regex.Match(("" + n.S("Value")).Replace(',', '.'), @"^\s*(-?[\d.]+)");
            if (m.Success) l.Add(new S { Id = id, Texto = n.S("Text"), Tipo = n.S("Type"), Valor = Json.Num(m.Groups[1].Value) ?? 0, Hw = abuelo.Trim() });
            return;
        }
        foreach (var h in n.L("Children")) Web(h as Obj, "" + n.S("Text"), padre, l, nivel + 1);
    }
    static readonly Dictionary<string, string> SALUD = new Dictionary<string, string> { { "Life", "vida" }, { "Percentage Used", "desgaste" }, { "Available Spare", "repuesto" }, { "Data Written", "escritoGB" }, { "Data Read", "leidoGB" }, { "Power On Hours", "horas" }, { "Power On Count", "encendidos" } };
    // «Distance to TjMax» (Intel) es lo que falta para el límite, no una temperatura
    static readonly Regex LIMITES = new Regex("Limit|Resolution|Critical|Warning|Distance", RegexOptions.IgnoreCase);
    static readonly string[] ORDEN = { "cpu", "placa", "gpu", "ram", "disco", "otro" };

    // cada marca llama a lo suyo de una forma: se queda con el mejor dato de cada cosa
    static readonly string[] VATIOS = { "GPU Core", "GPU Power", "GPU PPT", "GPU Total", "GPU Board Power", "GPU Package" };
    static void Grafica(SortedDictionary<string, Obj> gr, S n)
    {
        string dev = Regex.Replace(n.Id, @"/[a-z]+/\d+$", ""); Obj g; if (!gr.TryGetValue(dev, out g)) gr[dev] = g = new Obj("id", dev, "nombre", n.Hw); string x = n.Texto; double v = n.Valor;
        switch (n.Tipo)
        {
            case "Temperature": if (x == "GPU Core") g["temp"] = Math.Round(v); break;
            case "Load":
                if (x == "GPU Core") g["uso"] = Math.Round(v); else if ((x == "GPU Total" || x == "D3D 3D") && g.N("uso") == null) g["uso"] = Math.Round(Math.Min(100, v));
                else if (x == "GPU Memory Controller" || (x == "GPU Memory" && dev.StartsWith("/gpu-amd"))) g["usoMem"] = Math.Round(v); break;
            case "Power": int p = Array.IndexOf(VATIOS, x) + 1; if (p > g.D("_w")) { g["_w"] = p; g["vatios"] = Math.Round(v, 1); } break;
            case "Clock": if (x == "GPU Core") g["mhz"] = Math.Round(v); else if (x == "GPU Memory") g["memMhz"] = Math.Round(v); break;
            case "Control": if (g.N("ventilador") == null) g["ventilador"] = Math.Round(v); break;
            case "SmallData":
                if (x == "GPU Memory Used") g["vramMB"] = Math.Round(v); else if (x == "GPU Memory Total") g["vramTotMB"] = Math.Round(v);
                else if (x == "D3D Dedicated Memory Used" && g.N("vramMB") == null) g["vramMB"] = Math.Round(v); else if (x == "D3D Dedicated Memory Total" && g.N("vramTotMB") == null) g["vramTotMB"] = Math.Round(v); break;
        }
    }
    static string MarcaDe(Obj g) { string i = g.S("id"); return i.StartsWith("/gpu-nvidia") ? "NVIDIA" : i.StartsWith("/gpu-amd") ? "AMD" : "Intel"; }
    public static Obj Principal(ICollection<Obj> l, string nombre)
    {
        Obj m = null; double mp = -1; string pref = Equipo.Limpio(nombre);
        foreach (var g in l)
        {
            bool dentro = Equipo.Integrada(MarcaDe(g), g.S("nombre")); g["integrada"] = dentro; g.Remove("_w");
            double p = (pref.Length > 0 && string.Equals(Equipo.Limpio(g.S("nombre")), pref, StringComparison.OrdinalIgnoreCase) ? 1e12 : 0) + (dentro ? 0 : 1e9) + g.D("vramTotMB"); if (p > mp) { mp = p; m = g; }
        }
        return m;
    }

    public void Leer(bool atento)
    {
        var l = new List<S>();
        if (pc != null)
        {
            try { foreach (var h in (IEnumerable)pHard.GetValue(pc, null)) Recorre(h, l, atento); Fuente = "integrada"; }
            catch (Exception e) { while (e.InnerException != null) e = e.InnerException; Error = e.Message; Ok = false; return; }
        }
        else
        {
            // sin permisos: del servidor web de LibreHardwareMonitor, si el usuario lo tiene abierto
            if (DateTime.UtcNow < webEspera) return;
            try
            {
                var rq = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:8085/data.json"); rq.Proxy = null; rq.Timeout = 1500;
                using (var r = rq.GetResponse()) using (var sr = new StreamReader(r.GetResponseStream())) Web(Json.LeerObj(sr.ReadToEnd()), "", "", l, 0);
                Fuente = "LibreHardwareMonitor";
            }
            catch { webEspera = DateTime.UtcNow.AddSeconds(60); Ok = false; Fuente = "ninguna"; Temps = new List<Obj>(); Vent = new List<Obj>(); CpuW = Vcore = null; Gpu = null; return; }
        }
        var temps = new List<Obj>(); var vent = new List<Obj>(); var ctl = new Dictionary<string, double>(); var salud = new SortedDictionary<string, Obj>(StringComparer.Ordinal);
        double? w = null, vc = null, vc2 = null; var gr = new SortedDictionary<string, Obj>(StringComparer.Ordinal); var nucleos = new List<Obj>();
        foreach (var n in l)
        {
            string t = Tipo(n.Id); if (t == "gpu") Grafica(gr, n);
            switch (n.Tipo)
            {
                case "Temperature":
                    if (t == "gpu" && n.Texto == "GPU Core") { nucleos.Add(new Obj("nombre", n.Texto, "grupo", n.Hw, "tipo", t, "valor", Math.Round(n.Valor, 1), "id", n.Id)); break; }
                    if (!LIMITES.IsMatch(n.Texto)) temps.Add(new Obj("nombre", n.Texto, "grupo", n.Hw, "tipo", t, "valor", Math.Round(n.Valor, 1), "id", n.Id));
                    break;
                case "Fan": vent.Add(new Obj("nombre", n.Texto, "grupo", n.Hw, "tipo", t, "rpm", Math.Round(n.Valor), "id", n.Id)); break;
                case "Control": ctl[n.Id.Replace("/control/", "/fan/")] = Math.Round(n.Valor); break;
                case "Power":
                    if (t == "cpu" && (n.Texto == "Package" || n.Texto == "CPU Package")) w = Math.Round(n.Valor, 1);
                    break;
                case "Voltage":
                    if (vc == null && (n.Texto == "Vcore" || n.Texto == "CPU Vcore")) vc = Math.Round(n.Valor, 3);
                    else if (vc2 == null && t == "cpu" && (n.Texto == "CPU Core" || n.Texto == "Core (SVI2 TFN)")) vc2 = Math.Round(n.Valor, 3);
                    break;
                case "Level": case "Data": case "Factor":
                    // salud de los discos (SMART): vida, desgaste, datos escritos, horas
                    string campo; if (t != "disco" || !SALUD.TryGetValue(n.Texto, out campo)) break;
                    string dev = Regex.Replace(n.Id, @"/[a-z]+/\d+$", ""); Obj s; int num; int.TryParse(Regex.Replace(dev, @"^/\w+/", ""), out num);
                    if (!salud.TryGetValue(dev, out s)) salud[dev] = s = new Obj("dispositivo", dev, "num", num, "modelo", n.Hw);
                    s[campo] = Math.Round(n.Valor, 1); break;
            }
        }
        // la principal va en los datos de la gráfica; la temperatura de las demás, con el resto
        Obj pr = Principal(gr.Values, GpuPref); foreach (var x in nucleos) if (pr == null || !x.S("id").StartsWith(pr.S("id") + "/", StringComparison.Ordinal)) temps.Add(x);
        // porcentaje y quién lo controla: los canales de la placa en automático (BIOS) no dan porcentaje
        foreach (var v in vent)
        {
            string id = v.S("id"), t = v.S("tipo"); double p, max, rpm = v.D("rpm"); bool hay = ctl.TryGetValue(id, out p);
            v["pct"] = hay ? (object)p : null; v["modo"] = t == "gpu" ? "driver" : hay ? "software" : "BIOS";
            RpmMax.TryGetValue(id, out max); if (rpm > max) RpmMax[id] = max = rpm;
            v["max"] = max > 0 ? (object)max : null; v["conectado"] = rpm > 0 || max > 0 || t == "gpu";
        }
        Comparison<Obj> ord = (a, b) => { int c = Array.IndexOf(ORDEN, a.S("tipo")) - Array.IndexOf(ORDEN, b.S("tipo")); return c != 0 ? c : string.CompareOrdinal(a.S("id"), b.S("id")); };
        temps.Sort(ord); vent.Sort(ord); var ls = new List<Obj>(salud.Values); ls.Sort((a, b) => a.D("num").CompareTo(b.D("num")));
        Temps = temps; Vent = vent; Salud = ls; CpuW = w; Vcore = vc ?? vc2; Gpu = pr; Ok = true;
    }
    public double? Max(Func<Obj, bool> f) { double? m = null; foreach (var t in Temps) if (f(t)) m = Util.MaxN(m, t.N("valor")); return m; }
}
