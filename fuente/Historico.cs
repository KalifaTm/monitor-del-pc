// Lo que se guarda: consumo, histórico diario, curvas de los ventiladores, última hora de las gráficas, avisos y partidas.
// Mismos archivos y formatos que la versión anterior.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

public sealed partial class Nucleo
{
    const double EFICIENCIA = 0.87; double RESTO_W { get { return Portatil ? 10 : 45; } }   // placa, RAM, discos, ventiladores (estimado) y fuente de alimentación a carga baja-media
    readonly SortedDictionary<string, double[]> cons = new SortedDictionary<string, double[]>(StringComparer.Ordinal);                                   // día -> kWh, horas
    readonly SortedDictionary<string, SortedDictionary<string, double[]>> histDia = new SortedDictionary<string, SortedDictionary<string, double[]>>(StringComparer.Ordinal);   // día -> serie -> máx, suma, n
    readonly SortedDictionary<string, Dictionary<string, Dictionary<string, double[]>>> ventDias = new SortedDictionary<string, Dictionary<string, Dictionary<string, double[]>>>(StringComparer.Ordinal);   // día -> ventilador -> tramo -> n, suma
    readonly object cHist = new object(); readonly Queue<double?[]> historial = new Queue<double?[]>();
    public static readonly string[] CLAVES_HIST = { "t", "cpu", "cpuT", "gpu", "gpuT", "gpuW", "ram", "baja", "sube", "lee", "escribe", "ping", "pcW", "fps", "pingJuego" };
    public volatile string HistoricoJson = "{\"dias\":{}}", VentJson = "{}", AvisosJson = "[]", PartidasJson = "[]";
    readonly List<object> avisos = new List<object>(), partidas = new List<object>();
    public object AvisoUlt { get { return avisos.Count > 0 ? ((Obj)avisos[0]).V("t") : 0; } }

    // un archivo dañado no se pisa: se aparta con «.roto»
    object Cargar(string n) { string t = Util.Leer(Datos(n)); if (string.IsNullOrEmpty(t)) return null; try { return Json.Leer(t); } catch { try { File.Copy(Datos(n), Datos(n) + ".roto", true); } catch { } Anota("dañado: " + n); return null; } }
    void CargarHistoricos()
    {
        var j = Cargar("consumo.json") as Obj; if (j != null && j.O("dias") != null) foreach (var k in j.O("dias")) { var o = k.Value as Obj; if (o != null) cons[k.Key] = new[] { o.D("kWh"), o.D("horas") }; }
        j = Cargar("historico.json") as Obj;
        if (j != null && j.O("dias") != null) foreach (var k in j.O("dias")) { var s = new SortedDictionary<string, double[]>(StringComparer.Ordinal); if (k.Value is Obj) foreach (var q in (Obj)k.Value) { var o = q.Value as Obj; if (o != null) s[q.Key] = new[] { o.D("max"), o.D("suma"), o.D("n") }; } histDia[k.Key] = s; }
        j = Cargar("ventiladores.json") as Obj;
        if (j != null)
        {
            if (j.O("max") != null) foreach (var k in j.O("max")) Sens.RpmMax[k.Key] = Json.Num(k.Value) ?? 0;
            if (j.O("dias") != null) foreach (var dia in j.O("dias"))
                {
                    var dv = new Dictionary<string, Dictionary<string, double[]>>(); if (dia.Value is Obj) foreach (var v in (Obj)dia.Value) { var t = new Dictionary<string, double[]>(); if (v.Value is Obj) foreach (var c in (Obj)v.Value) { var o = c.Value as Obj; if (o != null) t[c.Key] = new[] { o.D("n"), o.D("suma") }; } dv[v.Key] = t; }
                    ventDias[dia.Key] = dv;
                }
        }
        var l = Cargar("historial.json") as List<object>; long desde = Util.MsAhora() / 1000 - 3600;
        if (l != null) foreach (var x in l) { var f = x as List<object>; if (f == null || f.Count < 15 || !((Json.Num(f[0]) ?? 0) >= desde)) continue; var r = new double?[15]; for (int i = 0; i < 15; i++) r[i] = Json.Num(f[i]); historial.Enqueue(r); }
        l = Cargar("avisos.json") as List<object>; if (l != null) foreach (var x in l) if (x is Obj) avisos.Add(x); AvisosJson = Json.Texto(avisos);
        foreach (Obj a in avisos) { string k = a.S("k"); if (k != null && !ultimoAviso.ContainsKey(k)) ultimoAviso[k] = Util.DeMs(a.D("t")); }
        l = Cargar("partidas.json") as List<object>; if (l != null) foreach (var x in l) if (x is Obj) partidas.Add(x); PartidasJson = Json.Texto(partidas);
        HistoricoJson = TextoHistorico(); VentJson = Json.Texto(Curvas());
    }
    string TextoHistorico()
    {
        while (histDia.Count > 400) { string p = null; foreach (var k in histDia.Keys) { p = k; break; } histDia.Remove(p); }
        var dias = new Obj(); foreach (var d in histDia) { var o = new Obj(); foreach (var s in d.Value) { var e = s.Value; o[s.Key] = new Obj("max", Math.Round(e[0], 1), "med", Math.Round(e[1] / Math.Max(1, e[2]), 1), "suma", Math.Round(e[1], 1), "n", e[2]); } dias[d.Key] = o; }
        return Json.Texto(new Obj("dias", dias));
    }
    public string HistorialJson()
    {
        var b = new StringBuilder("{\"claves\":"); Json.Escribir(b, CLAVES_HIST); b.Append(",\"filas\":"); lock (cHist) Json.Escribir(b, historial); return b.Append('}').ToString();
    }
    void Historial(long t, double?[] v)
    {
        var f = new double?[15]; f[0] = t; Array.Copy(v, 0, f, 1, 14);
        lock (cHist) { historial.Enqueue(f); while (historial.Count > 1800 || (historial.Count > 1 && historial.Peek()[0] < t - 3600)) historial.Dequeue(); }
    }
    public void GuardarTodo()
    {
        var dias = new Obj(); foreach (var k in cons) dias[k.Key] = new Obj("kWh", Math.Round(k.Value[0], 4), "horas", Math.Round(k.Value[1], 3));
        Util.IntentaGuardar(Datos("consumo.json"), Json.Texto(new Obj("nota", "kWh estimados a la pared mientras el monitor estaba en marcha", "dias", dias)));
        HistoricoJson = TextoHistorico(); Util.IntentaGuardar(Datos("historico.json"), HistoricoJson);
        string h; lock (cHist) h = Json.Texto(historial); Util.IntentaGuardar(Datos("historial.json"), h);
        if (ventDias.Count > 0)
        {
            while (ventDias.Count > 90) { string p = null; foreach (var k in ventDias.Keys) { p = k; break; } ventDias.Remove(p); }
            var vd = new Obj(); foreach (var d in ventDias) { var dv = new Obj(); foreach (var v in d.Value) { var t = new Obj(); foreach (var c in v.Value) t[c.Key] = new Obj("n", c.Value[0], "suma", Math.Round(c.Value[1])); dv[v.Key] = t; } vd[d.Key] = dv; }
            Util.IntentaGuardar(Datos("ventiladores.json"), Json.Texto(new Obj("nota", "rpm de cada ventilador por tramos de 2 °C de su temperatura de referencia (CPU o GPU), por día", "max", Sens.RpmMax, "dias", vd)));
            VentJson = Json.Texto(Curvas());
        }
        GuardarUso();
    }

    // ---------- consumo eléctrico (estimado) ----------
    double Consumo(Obj d, DateTime t0, double uso, double gpuW)
    {
        double? w = Sens.CpuW; bool est = w == null; double cpuW = w ?? (Portatil ? 4 + uso * 0.35 : 20 + uso), pcW = (cpuW + gpuW + RESTO_W) / EFICIENCIA; string dia = t0.ToString("yyyy-MM-dd"), mes = t0.ToString("yyyy-MM");
        double[] c; if (!cons.TryGetValue(dia, out c)) cons[dia] = c = new double[2];
        if (ultT != DateTime.MinValue) { double dt = (t0 - ultT).TotalSeconds; if (dt > 0 && dt < 30) { c[0] += pcW * dt / 3600000; c[1] += dt / 3600; } }
        ultT = t0; double mk = 0, mh = 0; var dias = new List<object>(); int i = cons.Count;
        foreach (var k in cons) { if (k.Key.StartsWith(mes, StringComparison.Ordinal)) { mk += k.Value[0]; mh += k.Value[1]; } if (i-- <= 31) dias.Add(new Obj("dia", k.Key, "kWh", Math.Round(k.Value[0], 3), "horas", Math.Round(k.Value[1], 2))); }
        d["consumo"] = new Obj("pcW", Math.Round(pcW), "cpuW", Math.Round(cpuW, 1), "gpuW", Math.Round(gpuW, 1), "restoW", RESTO_W, "eficiencia", EFICIENCIA, "cpuEstimado", est, "hoyKWh", Math.Round(c[0], 3), "hoyHoras", Math.Round(c[1], 2), "mesKWh", Math.Round(mk, 3), "mesHoras", Math.Round(mh, 1), "dias", dias);
        return pcW;
    }

    // ---------- máximo y media de cada día, y curva de cada ventilador ----------
    void AnotarDia(DateTime t0, double uso, double? cT, double? gT, double? gU, double pcW)
    {
        string dia = t0.ToString("yyyy-MM-dd"); SortedDictionary<string, double[]> h; if (!histDia.TryGetValue(dia, out h)) histDia[dia] = h = new SortedDictionary<string, double[]>(StringComparer.Ordinal);
        Action<string, double?> A = (k, v) => { if (v == null || double.IsNaN(v.Value)) return; double[] e; if (!h.TryGetValue(k, out e)) h[k] = e = new[] { v.Value, 0, 0 }; if (v > e[0]) e[0] = v.Value; e[1] += v.Value; e[2]++; };
        Func<string, string, string> tiene = (a, b) => a != null && a.IndexOf(b, StringComparison.OrdinalIgnoreCase) >= 0 ? a : null;
        A("cpuT", cT); A("gpuT", gT); A("gpuHS", HotSpot()); A("vrm", Sens.Max(x => x.S("tipo") == "placa" && (tiene(x.S("nombre"), "VRM") != null || tiene(x.S("nombre"), "MOS") != null)));
        foreach (var t in new[] { "placa", "ram", "disco" }) A(t, Sens.Max(x => x.S("tipo") == t));
        A("cpu", Math.Round(uso, 1)); A("gpu", gU); A("pcW", pcW); A("ventRad", Radiador());
        if (uso >= 50) A("cpuTcarga", cT); if (gU >= 80) A("gpuTcarga", gT);   // temperatura bajo carga: la que delata polvo o pasta térmica seca
        foreach (var v in Sens.Vent)
        {
            double? temp = v.S("tipo") == "gpu" ? gT : cT; if (!v.B("conectado") || temp == null) continue; string id = v.S("id"), caja = ((int)(Math.Floor(temp.Value / 2) * 2)).ToString();
            Dictionary<string, Dictionary<string, double[]>> dv; if (!ventDias.TryGetValue(dia, out dv)) ventDias[dia] = dv = new Dictionary<string, Dictionary<string, double[]>>();
            Dictionary<string, double[]> c; if (!dv.TryGetValue(id, out c)) dv[id] = c = new Dictionary<string, double[]>(); double[] e; if (!c.TryGetValue(caja, out e)) c[caja] = e = new double[2]; e[0]++; e[1] += v.D("rpm");
        }
    }
    double? HotSpot() { var g = Sens.Gpu; string de = g == null ? "/gpu" : g.S("id") + "/"; return Sens.Max(x => x.S("tipo") == "gpu" && x.S("id").StartsWith(de, StringComparison.Ordinal) && x.S("nombre").IndexOf("Hot Spot", StringComparison.OrdinalIgnoreCase) >= 0); }
    // el ventilador del procesador: cada placa lo llama a su manera, y si no tiene nombre suele ser el primero
    double? Radiador() { double? p = null; foreach (var v in Sens.Vent) { if (v.S("tipo") != "placa") continue; if (v.S("nombre").StartsWith("CPU Fan", StringComparison.Ordinal)) return v.N("rpm"); if (p == null && v.D("max") > 0) p = v.N("rpm"); } return p; }
    // solo es un fallo si antes giraba y hace falta: hay ventiladores que se paran en frío, y portátiles que lo hacen siempre
    double? VentiladorCpu(double? cT, double lim) { if (!Sens.Ok || Portatil || cT < 50) return null; foreach (var v in Sens.Vent) if (v.S("tipo") == "placa" && v.S("nombre").StartsWith("CPU Fan", StringComparison.Ordinal)) return v.D("max") > lim ? v.N("rpm") : null; return null; }
    // «base» = días anteriores a los últimos 7; «reciente» = últimos 7. Caída = cuánto gira menos ahora a la misma temperatura
    readonly Dictionary<string, double?> caidas = new Dictionary<string, double?>();
    Obj Curvas()
    {
        string corte = DateTime.Now.AddDays(-7).ToString("yyyy-MM-dd"); var ac = new Dictionary<string, SortedDictionary<int, double[]>[]>();
        foreach (var d in ventDias) foreach (var v in d.Value)
            {
                SortedDictionary<int, double[]>[] a; if (!ac.TryGetValue(v.Key, out a)) ac[v.Key] = a = new[] { new SortedDictionary<int, double[]>(), new SortedDictionary<int, double[]>() }; var p = a[string.CompareOrdinal(d.Key, corte) > 0 ? 1 : 0];
                foreach (var c in v.Value) { int t; if (!int.TryParse(c.Key, out t)) continue; double[] e; if (!p.TryGetValue(t, out e)) p[t] = e = new double[2]; e[0] += c.Value[0]; e[1] += c.Value[1]; }
            }
        var r = new Obj(); caidas.Clear();
        foreach (var a in ac)
        {
            var ls = new List<object>[2]; for (int k = 0; k < 2; k++) { ls[k] = new List<object>(); foreach (var c in a.Value[k]) if (c.Value[0] > 0) ls[k].Add(new Obj("t", c.Key, "rpm", Math.Round(c.Value[1] / c.Value[0]), "n", c.Value[0])); }
            // tramos con 30 muestras o más en las dos curvas; con 3 tramos o más, mediana de la caída en %
            var ca = new List<double>(); foreach (var c in a.Value[1]) { double[] b; if (c.Value[0] >= 30 && a.Value[0].TryGetValue(c.Key, out b) && b[0] >= 30 && b[1] > 0) ca.Add((1 - Math.Round(c.Value[1] / c.Value[0]) / Math.Round(b[1] / b[0])) * 100); }
            double? caida = null; if (ca.Count >= 3) { ca.Sort(); caida = Math.Round(ca[ca.Count / 2], 1); } caidas[a.Key] = caida; double max; r[a.Key] = new Obj("base", ls[0], "reciente", ls[1], "max", Sens.RpmMax.TryGetValue(a.Key, out max) ? (object)max : null, "caida", caida);
        }
        return r;
    }
    DateTime ultDesgaste = DateTime.MinValue; readonly Dictionary<string, DateTime> avisoDesgaste = new Dictionary<string, DateTime>();
    void RevisarDesgaste(DateTime t0)
    {
        if (Math.Abs((t0 - ultDesgaste).TotalMinutes) < 60) return; ultDesgaste = t0;
        foreach (var c in caidas)
        {
            DateTime u; if (c.Value == null || c.Value < 20 || (avisoDesgaste.TryGetValue(c.Key, out u) && (t0 - u).TotalHours < 24)) continue; avisoDesgaste[c.Key] = t0; string nom = c.Key; foreach (var v in Sens.Vent) if (v.S("id") == c.Key) nom = v.S("nombre") == "CPU Fan" ? "del procesador (CPU_FAN)" : v.S("nombre");
            Avisar("ventDesgaste", "El ventilador " + nom + " gira un " + Math.Round(c.Value.Value) + " % menos que hace semanas a la misma temperatura: limpia el polvo o revisa el ventilador.");
        }
    }

    // ---------- avisos: también con la ventana cerrada. Solo se enseñan dentro del monitor ----------
    sealed class Regla { public string K, Nombre, Unidad; public double Lim; public bool Mayor, Apagada, Rapida; public int Enfriar = 300; }
    static readonly Regla[] REGLAS = {
        new Regla { K = "cpuT", Nombre = "Temperatura del procesador", Unidad = "°C", Lim = 85, Mayor = true }, new Regla { K = "gpuT", Nombre = "Temperatura de la gráfica", Unidad = "°C", Lim = 80, Mayor = true },
        new Regla { K = "cpu", Nombre = "Uso del procesador", Unidad = "%", Lim = 95, Mayor = true }, new Regla { K = "gpu", Nombre = "Uso de la gráfica", Unidad = "%", Lim = 99, Mayor = true, Apagada = true },
        new Regla { K = "ram", Nombre = "Memoria en uso", Unidad = "%", Lim = 90, Mayor = true }, new Regla { K = "disco", Nombre = "Espacio libre en una unidad", Unidad = "%", Lim = 10 },
        new Regla { K = "ping", Nombre = "Latencia a internet", Unidad = "ms", Lim = 150, Mayor = true }, new Regla { K = "ventRad", Nombre = "Ventilador del procesador", Unidad = "rpm", Lim = 300, Rapida = true },
        new Regla { K = "discoVida", Nombre = "Vida restante de un SSD", Unidad = "%", Lim = 20, Enfriar = 86400 } };
    public volatile Obj Reglas; public volatile bool BorrarAvisos; readonly Dictionary<string, DateTime> racha = new Dictionary<string, DateTime>(), ultimoAviso = new Dictionary<string, DateTime>();
    void RevisarAvisos(DateTime t0, double? cT, double? gT, double cpu, double? gU, double ram, double? ping, List<object> salud)
    {
        int nuevos = 0; Obj peorU = null; double? libre = null, vida = null;
        foreach (Obj u in unidades) if (u.D("totalGB") > 0) { double p = u.D("libreGB") / u.D("totalGB") * 100; if (libre == null || p < libre) { libre = p; peorU = u; } }
        if (salud != null) foreach (Obj s in salud) { var v = s.N("vida"); if (v != null && (vida == null || v < vida)) vida = v; }
        foreach (var R in REGLAS)
        {
            double? v = null; switch (R.K) { case "cpuT": v = cT; break; case "gpuT": v = gT; break; case "cpu": v = cpu; break; case "gpu": v = gU; break; case "ram": v = ram; break; case "disco": v = libre; break; case "ping": v = Son.Ultimo == null ? (double?)null : ping ?? 9999; break; case "ventRad": break; case "discoVida": v = vida; break; }
            var c = Reglas == null ? null : Reglas.O(R.K); bool on = c != null && c.V("on") != null ? c.B("on") : !R.Apagada; double lim = (c == null ? null : c.N("lim")) ?? (R.K == "cpuT" && Portatil ? 95 : R.Lim); if (R.K == "ventRad") v = VentiladorCpu(cT, lim);
            if (!on || v == null || !(R.Mayor ? v >= lim : v <= lim)) { racha.Remove(R.K); continue; }
            DateTime r0, ua; if (!racha.TryGetValue(R.K, out r0) || r0 > t0) racha[R.K] = r0 = t0;
            if ((t0 - r0).TotalSeconds < (R.Rapida ? 2 : 8) || (ultimoAviso.TryGetValue(R.K, out ua) && Math.Abs((t0 - ua).TotalSeconds) < R.Enfriar)) continue;
            ultimoAviso[R.K] = t0; string texto = R.Nombre + ": " + (R.K == "ping" && v == 9999 ? "sin respuesta" : Math.Round(v.Value) + " " + R.Unidad) + " (límite " + lim + " " + R.Unidad + ")";
            if (R.K == "disco") texto = "Queda poco espacio en " + peorU.S("letra") + ": " + Math.Round(peorU.D("libreGB")) + " GB libres";
            Apuntar(t0, R.K, texto); if (partida != null) partida.Avisos++; nuevos++;
        }
        string[] x; while (avisosNuevos.TryDequeue(out x)) { Apuntar(t0, x[0], x[1]); nuevos++; }
        if (BorrarAvisos) { avisos.Clear(); BorrarAvisos = false; nuevos++; }
        if (avisos.Count > 200) avisos.RemoveRange(200, avisos.Count - 200);
        if (nuevos > 0) { AvisosJson = Json.Texto(avisos); Util.IntentaGuardar(Datos("avisos.json"), AvisosJson); }
    }
    void Apuntar(DateTime t0, string k, string texto) { long t = Util.Ms(t0); if (avisos.Count > 0 && ((Obj)avisos[0]).D("t") == t) t++; avisos.Insert(0, new Obj("t", t, "k", k, "texto", texto, "juego", partida == null ? null : partida.Nombre, "vigilando", !Visible)); }

    // ---------- partidas: cuando un juego presenta fotogramas y usa la gráfica, se guarda un resumen al acabar ----------
    sealed class Par
    {
        public string Nombre, PingDe, Servidor; public DateTime Inicio, Visto, UltT; public int N, Avisos, PingN, PingEnv, PingPerd, Cortes0; public double Cpu, GpuU, Pc, KWh, Ping;
        public double? CpuT, GpuT, GpuHS, Ram, PingMax;
    }
    Par partida;
    static readonly HashSet<string> NO_JUEGOS = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "msedge", "msedgewebview2", "chrome", "firefox", "opera", "opera_gx", "brave", "vivaldi", "Claude", "Discord", "Spotify", "Code", "explorer",
        "obs64", "steamwebhelper", "EpicGamesLauncher", "Teams", "ms-teams", "WhatsApp", "Telegram", "ApplicationFrameHost", "TextInputHost", "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost", "LockApp", "Widgets", "SystemSettings", "PhoneExperienceHost", "PrismLauncher", "vlc", "mpc-hc64", "dwm", "MonitorPC", "powershell", "cmd", "WindowsTerminal", "conhost", "Taskmgr", "SearchApp", "LockApp", "SteamLauncher" };
    Obj ResumenPartida()
    {
        var p = partida; return new Obj("juego", p.Nombre, "inicio", Util.Ms(p.Inicio), "fin", Util.Ms(p.Visto), "durS", (int)(p.Visto - p.Inicio).TotalSeconds, "fps", Marcos.JSumaMs > 0 ? (object)Math.Round(Marcos.JMarcos * 1000 / Marcos.JSumaMs, 1) : null, "bajo1", Marcos.JMarcos > 0 ? Marcos.Bajo(0.01) : null, "bajo01", Marcos.JMarcos > 0 ? Marcos.Bajo(0.001) : null,
            "cpuTmax", p.CpuT, "gpuTmax", p.GpuT, "gpuHSmax", p.GpuHS, "cpuMedia", p.N > 0 ? (object)Math.Round(p.Cpu / p.N, 1) : null, "gpuMedia", p.N > 0 ? (object)Math.Round(p.GpuU / p.N, 1) : null, "ping", p.PingN > 0 ? (object)Math.Round(p.Ping / p.PingN) : null, "pingMax", p.PingMax, "pingPerd", p.PingEnv > 0 ? (object)Math.Round(p.PingPerd * 100.0 / p.PingEnv, 1) : null,
            "pingDe", p.PingDe, "servidor", p.Servidor, "cortes", Math.Max(0, Son.CortesN - p.Cortes0), "ramMax", p.Ram, "pcWmedio", p.N > 0 ? (object)Math.Round(p.Pc / p.N) : null, "kWh", Math.Round(p.KWh, 4), "avisos", p.Avisos);
    }
    void Partida(Obj d, DateTime t0, List<Candidato> cand, Func<string, double> gpuDe, double? cT, double? gT, double? gU, double ram, double pcW, Obj lat)
    {
        string j = null; double mx = -1; foreach (var c in cand) if (!NO_JUEGOS.Contains(c.Nombre)) { double v = gpuDe(c.Nombre); if (v > mx) { mx = v; j = c.Nombre; } }
        bool es = j != null && mx >= 15; if (es && partida != null && partida.Nombre != j) CerrarPartida();
        if (es && partida == null) { partida = new Par { Nombre = j, Inicio = t0, Visto = t0, UltT = t0, Cortes0 = Son.CortesN }; Marcos.EmpezarPartida(j); JuegoNombre = j; IniciarModoJuego(j); Son.Despertar(); }
        var p = partida; if (p == null) { JuegoNombre = null; return; }
        if (es)
        {
            p.Visto = t0; p.N++; p.Cpu += S.Uso; p.GpuU += gU ?? 0; p.Pc += pcW; double dt = (t0 - p.UltT).TotalSeconds; if (dt > 0 && dt < 30) p.KWh += pcW * dt / 3600000;
            p.CpuT = Util.MaxN(p.CpuT, cT); p.GpuT = Util.MaxN(p.GpuT, gT); p.Ram = Util.MaxN(p.Ram, ram); p.GpuHS = Util.MaxN(p.GpuHS, HotSpot());
            // ping: al servidor del juego si se ha encontrado; si no, a internet
            Obj o = lat == null ? null : lat.O("juego"); string de = o != null ? "servidor" : null; if (o == null && lat != null) { o = lat.O("internet"); de = o == null ? null : "internet"; }
            if (de != null)
            {
                if (de == "servidor" && p.PingDe != "servidor") { p.Ping = 0; p.PingN = p.PingEnv = p.PingPerd = 0; p.PingMax = null; }
                p.PingDe = de; if (de == "servidor") p.Servidor = o.S("ip") + ":" + o.S("puerto"); p.PingEnv++; var v = o.N("ultimo"); if (v == null) p.PingPerd++; else { p.Ping += v.Value; p.PingN++; p.PingMax = Util.MaxN(p.PingMax, v); }
            }
        }
        p.UltT = t0; if ((t0 - p.Visto).TotalSeconds > 60) CerrarPartida(); else d["partida"] = ResumenPartida();   // un minuto sin el juego: partida terminada
        JuegoNombre = partida == null ? null : partida.Nombre;
    }
    void CerrarPartida()
    {
        if (partida == null) return; TerminarModoJuego();
        if ((partida.Visto - partida.Inicio).TotalSeconds >= 120 && Marcos.JMarcos > 0) { partidas.Insert(0, ResumenPartida()); if (partidas.Count > 500) partidas.RemoveRange(500, partidas.Count - 500); PartidasJson = Json.Texto(partidas); Util.IntentaGuardar(Datos("partidas.json"), PartidasJson); }
        Marcos.AcabarPartida(); partida = null; JuegoNombre = null;
    }

    // ---------- modo juego: plan de energía, prioridad del juego y aviso de programas pesados ----------
    public volatile Obj ModoJuego = new Obj("on", false, "plan", null, "pesados", true, "prioridad", false), ModoJuegoEstado, PrioJuego; string planAntes; readonly List<int> prioSubidos = new List<int>();
    static readonly HashSet<string> NO_PESADOS = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "System", "Memory Compression", "Registry", "vmmem", "MsMpEng", "dwm", "audiodg", "csrss", "svchost", "explorer", "powershell", "MonitorPC" };
    void IniciarModoJuego(string nombre)
    {
        var mj = ModoJuego;
        if (mj.B("prioridad")) { foreach (int id in PidsDe(nombre)) try { using (var p = Process.GetProcessById(id)) if (p.PriorityClass == ProcessPriorityClass.Normal) { p.PriorityClass = ProcessPriorityClass.High; prioSubidos.Add(id); } } catch { } PrioJuego = new Obj("juego", nombre, "n", prioSubidos.Count); }
        if (!mj.B("on")) return;
        try
        {
            string plan = string.IsNullOrEmpty(mj.S("plan")) ? Energia.Rendimiento() : mj.S("plan"), antes = Energia.Activo(); if (plan != null && antes != null && plan != antes) { Energia.Activar(plan); planAntes = antes; Util.IntentaGuardar(Datos("plan-antes.txt"), antes); }
            ModoJuegoEstado = new Obj("juego", nombre, "plan", plan, "antes", antes, "cambiado", planAntes != null, "desde", Util.MsAhora());
            if (mj.B("pesados"))
            {
                var l = grupos.FindAll(g => !string.Equals(g.Nombre, nombre, StringComparison.OrdinalIgnoreCase) && !NO_PESADOS.Contains(g.Nombre) && (g.Cpu >= 5 || g.Ram >= 1500 * 1048576.0)); l.Sort((a, b) => (b.Cpu * 100 + b.Ram / 1048576).CompareTo(a.Cpu * 100 + a.Ram / 1048576));
                if (l.Count > 0) { var t = new List<string>(); foreach (var g in l) if (t.Count < 4) t.Add(g.Nombre + " (" + Math.Round(g.Cpu) + " % CPU, " + Math.Round(g.Ram / 1073741824, 1) + " GB)"); string nj = nombre == "javaw" ? "Minecraft (Java)" : nombre == "Minecraft.Windows" ? "Minecraft (Bedrock)" : nombre == "sf2" ? "Special Force 2" : nombre; Avisar("modojuego", "Jugando a " + nj + " con programas pesados en segundo plano: " + string.Join(", ", t.ToArray())); }
            }
        }
        catch (Exception e) { Anota("modo juego: " + e.Message); }
    }
    void TerminarModoJuego()
    {
        if (planAntes != null) { try { Energia.Activar(planAntes); } catch { } planAntes = null; try { File.Delete(Datos("plan-antes.txt")); } catch { } }
        foreach (int id in prioSubidos) try { using (var p = Process.GetProcessById(id)) p.PriorityClass = ProcessPriorityClass.Normal; } catch { }
        prioSubidos.Clear(); PrioJuego = null; ModoJuegoEstado = null;
    }
    // si el monitor murió a mitad de una partida, el plan de energía de antes quedó apuntado
    public void RecuperarPlan() { string f = Datos("plan-antes.txt"), g = Util.Leer(f); if (g == null) return; try { Energia.Activar(g.Trim()); } catch { } try { File.Delete(f); } catch { } }
}
