// Estado del monitor y vuelta de medida. Con la ventana abierta mide todo cada 2 s; cerrada o tapada, solo lo que hace
// falta para avisar y guardar el histórico, cada 10 s (5 s si hay una partida).
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

public sealed class Grupo { public string Nombre; public double Cpu, Ram, Io, Gpu, RedB, RedS; public int N; }

public sealed partial class Nucleo
{
    public readonly string Raiz, DirDatos, DirHerr, DirMod; public Obj Config; public readonly bool Admin;
    public volatile bool Seguir = true; public volatile string JuegoNombre, Puerta, Seccion = "";
    public Sistema S = new Sistema(); public DiscosActividad Discos = new DiscosActividad(); public RedActividad Red = new RedActividad();
    public Nvml Gpu = new Nvml(); public Sensores Sens = new Sensores(); public Fps Marcos; public Sonda Son; public Ayudante Ayu; public RedProcesos RedP;
    readonly AutoResetEvent despierta = new AutoResetEvent(false); readonly ConcurrentQueue<string[]> avisosNuevos = new ConcurrentQueue<string[]>();
    long ultVisible = long.MinValue / 2, ultPagina = long.MinValue / 2;   // en ms desde el encendido (no cambian con la hora)
    static long Tic { get { return Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency; } }
    public bool Visible { get { return Tic - Interlocked.Read(ref ultVisible) < 9000; } }       // la ventana se está viendo
    public bool Ventana { get { return Tic - Interlocked.Read(ref ultPagina) < 180000; } }      // hay ventana, aunque esté tapada
    public string Datos(string n) { return Path.Combine(DirDatos, n); }
    public void Avisar(string k, string texto) { avisosNuevos.Enqueue(new[] { k, texto }); }

    public Nucleo(string raiz, string datos)
    {
        Raiz = raiz; DirDatos = datos ?? Path.Combine(raiz, "datos"); DirHerr = Path.Combine(raiz, "herramientas"); DirMod = Path.Combine(raiz, "modulos");
        Directory.CreateDirectory(DirDatos); Directory.CreateDirectory(Datos("cache"));
        Config = Json.LeerObj(Util.Leer(Datos("config.json"))) ?? new Obj();
        using (var id = System.Security.Principal.WindowsIdentity.GetCurrent()) Admin = new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        if (Config.B("sinNvml")) Gpu.Quitar();   // para las pruebas con gráficas de otras marcas
        Marcos = new Fps(Path.Combine(DirHerr, "PresentMon.exe"));
        string info = Util.Leer(Datos(@"cache\info.json")); if (info != null) PonerInfo(info);
        Reglas = Json.LeerObj(Util.Leer(Datos("reglas.json")));
        var m = Json.LeerObj(Util.Leer(Datos("modojuego.json"))); if (m != null) ModoJuego = new Obj("on", m.B("on"), "plan", m.S("plan"), "pesados", m.B("pesados"), "prioridad", m.B("prioridad"));
        CargarHistoricos(); CargarUso(); Son = new Sonda(this); Ayu = new Ayudante(this);
    }
    readonly object cLog = new object(); int nLog;
    public void Anota(string t)
    {
        lock (cLog)
        {
            if (nLog++ > 500) return;   // un fallo que se repite no llena el disco
            try { string f = Datos("monitor.log"); if (File.Exists(f) && new FileInfo(f).Length > 300000) { File.Delete(f + ".1"); File.Move(f, f + ".1"); } File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + t + "\r\n"); } catch { }
        }
    }

    // ---------- datos fijos del equipo (los lee el ayudante y quedan en caché) ----------
    public volatile string Info = "{}"; public volatile Obj GpuInfo; public volatile bool Portatil; volatile Dictionary<string, string> discoNombre = new Dictionary<string, string>();
    public Obj DiscoNombres { get { var o = new Obj(); foreach (var k in discoNombre) o[k.Key] = k.Value; return o; } }
    public void PonerInfo(string j)
    {
        var o = Json.LeerObj(j); if (o == null || o.O("cpu") == null) return;
        Info = j; GpuInfo = o.O("gpu"); Portatil = o.B("portatil"); Sens.GpuPref = GpuInfo == null ? null : GpuInfo.S("nombre"); var d = new Dictionary<string, string>(); foreach (var x in o.L("discos")) { var q = x as Obj; if (q != null) d[q.S("num")] = q.S("modelo"); }
        discoNombre = d;
    }

    // ---------- ventana ----------
    volatile int serie; volatile bool completa; readonly object cDatos = new object(); Obj ultimo; string ultimoJson; int serieJson = -1;
    public string PedirDatos(string seccion, bool oculta)
    {
        Interlocked.Exchange(ref ultPagina, Tic);
        if (!oculta)
        {
            bool antes = Visible; Interlocked.Exchange(ref ultVisible, Tic); if (seccion != null) Seccion = seccion;
            if (!antes || !completa) { int s = serie; despierta.Set(); Son.Despertar(); for (int i = 0; i < 100 && Seguir && (serie == s || !completa); i++) Thread.Sleep(20); }
        }
        lock (cDatos)
        {
            if (ultimo == null) return "{\"cargando\":true}";
            if (serieJson != serie) { ultimoJson = Json.Texto(ultimo); serieJson = serie; }
            return ultimoJson;
        }
    }
    public void VentanaCerrada() { Interlocked.Exchange(ref ultVisible, long.MinValue / 2); Interlocked.Exchange(ref ultPagina, long.MinValue / 2); }
    volatile bool prisa; public void Despierta() { prisa = true; despierta.Set(); }
    public void Parar() { Seguir = false; despierta.Set(); Son.Despertar(); }

    // ---------- vuelta ----------
    Contadores pdh, pdhGpu; DateTime ultGpuEng = DateTime.MinValue, ultUnidades = DateTime.MinValue, ultGuardado = DateTime.Now, ultT = DateTime.MinValue, gpuBaja = DateTime.MinValue;
    int vuelta; bool visAnt; List<object> unidades = new List<object>(); List<Grupo> grupos = new List<Grupo>(); DateTime gruposT; Obj redProc;
    readonly Dictionary<string, double[]> redTot = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase); long redDesde = Util.MsAhora(); double yoRam; double? yoCpu;
    static readonly string[] PDH = {
        @"\Processor Information(_Total)\Processor Frequency", @"\Processor Information(*)\% Processor Performance", @"\System\Processor Queue Length", @"\System\Context Switches/sec", @"\System\System Calls/sec",
        @"\Memory\Page Faults/sec", @"\Memory\Pages/sec", @"\Memory\Modified Page List Bytes", @"\Memory\Standby Cache Normal Priority Bytes", @"\Memory\Standby Cache Reserve Bytes", @"\Memory\Standby Cache Core Bytes",
        @"\Memory\Free & Zero Page List Bytes", @"\Memory\Compressed Bytes", @"\Paging File(_Total)\% Usage" };
    const string MOTOR = @"\GPU Engine(*)\Utilization Percentage", MEM_PROPIA = @"\GPU Adapter Memory(*)\Dedicated Usage", MEM_PRESTADA = @"\GPU Adapter Memory(*)\Shared Usage"; double? memGpu;
    double? U(string r) { if (pdh == null) return null; double v = pdh.Uno(r); return double.IsNaN(v) ? (double?)null : v; }
    static double? GB(double? b) { return Util.R(b / 1073741824.0, 2); }

    public HashSet<int> PidsDe(string nombre) { var r = new HashSet<int>(); lock (S) foreach (var p in S.Procesos) if (string.Equals(p.Nombre, nombre, StringComparison.OrdinalIgnoreCase)) r.Add(p.Pid); return r; }

    public void Bucle()
    {
        if (Admin || Config.B("pruebas"))   // «pruebas»: con sensores y PresentMon falsos, para las pruebas automáticas
        {
            string lhm = Config.S("carpetaSensores"); if (string.IsNullOrEmpty(lhm) || !File.Exists(Path.Combine(lhm, "LibreHardwareMonitorLib.dll"))) lhm = Path.Combine(DirHerr, "lhm");
            if (!Sens.Abrir(lhm)) Anota("sensores: " + Sens.Error);
            RedP = new RedProcesos(); if (!RedP.Iniciar()) Anota("red por programa: " + RedP.Error);
        }
        else { RedP = new RedProcesos { Error = "hace falta administrador" }; }
        S.LeerCpu(); S.LeerProcesos(); Discos.Leer(); Red.Leer(); Puerta = Red.Puerta; EmpezarArranque(); despierta.WaitOne(700);
        int fallos = 0; bool limpio = false; var vivo = Stopwatch.StartNew();
        while (Seguir)
        {
            var t0 = DateTime.Now; bool vis = Visible; prisa = false;
            try { Vuelta(t0, vis); fallos = 0; }
            catch (Exception e) { Anota("medida: " + e); if (++fallos > 20) throw; }
            Ayu.Revisar();
            if (!limpio && vivo.Elapsed.TotalSeconds > 60) { limpio = true; Programa.SoltarMemoria(); }   // lo que solo se usó al arrancar
            int cada = vis ? 2000 : partida != null || Marcos.EnMarcha || medArr != null ? 5000 : 10000;
            while (Seguir)
            {
                int falta = cada - (int)(DateTime.Now - t0).TotalMilliseconds; if (falta <= 0 || falta > 10000) break;
                if (despierta.WaitOne(falta) && (!Seguir || prisa || Visible != vis)) break;
            }
        }
        GuardarTodo(); CerrarPartida(); Marcos.Apagar(); RedP.Dispose(); Sens.Cerrar(); Gpu.Cerrar(); if (pdh != null) pdh.Dispose(); if (pdhGpu != null) pdhGpu.Dispose();
    }

    public void Vuelta(DateTime t0, bool vis)
    {
        var cr = Stopwatch.StartNew(); var tiempos = new Obj(); bool abre = vis && !visAnt; visAnt = vis; if (abre) vuelta = 0;
        bool pesada = !vis || vuelta % 2 == 0 || vuelta == 1;
        // ---- contadores que solo se enseñan en la ventana ----
        if (vis) { if (pdh == null) { pdh = new Contadores(PDH); Thread.Sleep(120); } pdh.Recoger(); }
        else if (pdh != null) { pdh.Dispose(); pdh = null; }
        S.LeerCpu(); S.LeerRam();
        var d = new Obj("hora", t0.ToString("HH:mm:ss"), "t", Util.Ms(t0) / 1000);

        // ---------- CPU ----------
        var hilos = new List<object>(); double? mhz = null, mhzMax = null;
        if (vis)
        {
            double? bas = U(PDH[0]); var perf = new Dictionary<string, double>(); foreach (var kv in pdh.Leer(PDH[1])) perf[kv.Key] = kv.Value; double s = 0; int n = 0;
            for (int i = 0; i < Sistema.Nucleos; i++)
            {
                double p; double? m = null; if (bas > 0 && perf.TryGetValue("0," + i, out p) && p > 0) { m = Math.Round(bas.Value * p / 100); s += m.Value; n++; mhzMax = Util.MaxN(mhzMax, m); }
                hilos.Add(new Obj("uso", Math.Round(S.UsoHilo[i]), "mhz", m));
            }
            if (n > 0) mhz = Math.Round(s / n);
        }
        var cpu = new Obj("uso", Util.R(S.Uso), "sistema", Util.R(S.Nucleo), "usuario", Util.R(S.Usuario), "interrupciones", Util.R(S.Interrup), "mhz", mhz, "mhzMax", mhzMax, "hilos", hilos,
            "cola", Util.R(U(PDH[2]), 0), "cambiosCtx", Util.R(U(PDH[3]), 0), "llamadas", Util.R(U(PDH[4]), 0), "procesos", S.NProc, "subprocesos", S.NHilos, "identificadores", S.NIdent);
        d["cpu"] = cpu; d["encendidoS"] = (long)Sistema.EncendidoS;

        // ---------- RAM ----------
        double ramUso = S.RamTotal > 0 ? Math.Round((1 - S.RamLibre / S.RamTotal) * 100, 1) : 0;
        d["ram"] = new Obj("usadaGB", GB(S.RamTotal - S.RamLibre), "disponibleGB", GB(S.RamLibre), "uso", ramUso, "comprometidaGB", GB(S.Comprometida), "limiteGB", GB(S.Limite),
            "cacheGB", GB(U(PDH[8]) + U(PDH[9]) + U(PDH[10]) + U(PDH[7])), "libreGB", GB(U(PDH[11])), "comprimidaGB", GB(U(PDH[12])), "paginadoMB", Math.Round(S.Paginado / 1048576), "noPaginadoMB", Math.Round(S.NoPaginado / 1048576),
            "fallosPag", Util.R(U(PDH[5]), 0), "paginasSeg", Util.R(U(PDH[6]), 0), "archivoPag", Util.R(U(PDH[13])));

        // ---------- discos ----------
        Discos.Leer(); double lee = 0, esc = 0; var ld = new List<object>();
        foreach (var k in Discos.Lista)
        {
            string mod; discoNombre.TryGetValue(k.Num.ToString(), out mod); double l = Math.Round(k.Lee / 1048576, 2), e = Math.Round(k.Escribe / 1048576, 2); lee += l; esc += e;
            ld.Add(new Obj("id", (k.Num + " " + k.Letras).Trim(), "num", k.Num, "modelo", mod, "unidades", k.Letras, "activo", Math.Round(k.Activo), "leeMB", l, "escribeMB", e, "iops", Math.Round(k.Iops), "latLeeMs", Math.Round(k.LatL, 2), "latEscMs", Math.Round(k.LatE, 2), "cola", k.Cola));
        }
        d["discos"] = ld;
        if (unidades.Count == 0 || abre || (t0 - ultUnidades).TotalSeconds >= (vis ? 30 : 300) || ultUnidades > t0) { ultUnidades = t0; unidades = LeerUnidades(); }
        d["unidades"] = unidades;

        // ---------- red ----------
        Red.Leer(); Puerta = Red.Puerta; double baja = 0, sube = 0; var lr = new List<object>();
        foreach (var k in Red.Lista) { double b = Math.Round(k.Baja / 1024, 1), s = Math.Round(k.Sube / 1024, 1); baja += b; sube += s; lr.Add(new Obj("nombre", k.Nombre, "bajaKB", b, "subeKB", s, "mbps", Math.Round(k.Mbps), "errores", k.Errores)); }
        d["red"] = lr; if (vis) d["conexiones"] = RedActividad.Conexiones();
        var lat = Son.Ultimo; Obj li = lat == null ? null : lat.O("internet"), lro = lat == null ? null : lat.O("router"), lj = lat == null ? null : lat.O("juego");
        double? pingMs = li == null ? null : li.N("ultimo"), pingJ = lj == null ? null : lj.N("ultimo");
        d["pingMs"] = pingMs; d["pingRouterMs"] = lro == null ? null : lro.N("ultimo"); d["pingJuegoMs"] = pingJ; d["lat"] = lat;
        d["starlink"] = Starlink(t0, vis); d["seguridad"] = Ayu.Crudo("segResumen"); d["opt"] = Ayu.Crudo("optResumen");
        tiempos["sistema"] = cr.ElapsedMilliseconds; cr.Restart();

        // ---------- gráfica ----------
        var g = Gpu.Leer(vis); 
        // AMD, Intel o una NVIDIA sin NVML: de los sensores; y si tampoco están, el uso y la memoria los cuenta Windows
        var gi = GpuInfo; bool dentro = false;
        if (g == null) { var x = Sens.Gpu; if (x != null) { g = new Obj(); foreach (var k in x) g[k.Key] = k.Value; } else if (gi != null && !gi.B("sinDriver")) g = new Obj("integrada", gi.B("integrada")); dentro = g != null && g.B("integrada"); }
        bool hayUso = g != null && g.N("uso") != null; double usoG = hayUso ? g.D("uso") : 0;
        var gpuPid = new Dictionary<int, Dictionary<string, double>>(); var motores = new SortedDictionary<string, double>(StringComparer.Ordinal);
        bool quiereMotor = (vis || Marcos.EnMarcha || !hayUso) && pesada;
        if (quiereMotor)
        {
            if (pdhGpu == null) pdhGpu = new Contadores(new[] { MOTOR, MEM_PROPIA, MEM_PRESTADA }); else pdhGpu.Recoger();
            if (g != null && (dentro || g.N("vramMB") == null)) memGpu = MemoriaGrafica(pdhGpu.Leer(MEM_PROPIA), dentro ? pdhGpu.Leer(MEM_PRESTADA) : null);
            ultGpuEng = t0;
            foreach (var kv in pdhGpu.Leer(MOTOR))
            {
                int pid; string tipo; if (!Motor(kv.Key, out pid, out tipo)) continue; double v;
                motores.TryGetValue(tipo, out v); motores[tipo] = v + kv.Value; if (kv.Value <= 0) continue;
                Dictionary<string, double> m; if (!gpuPid.TryGetValue(pid, out m)) gpuPid[pid] = m = new Dictionary<string, double>(); m.TryGetValue(tipo, out v); m[tipo] = v + kv.Value;
            }
            motoresUlt = motores;
        }
        else if (pdhGpu != null && !vis && (t0 - ultGpuEng).TotalSeconds > 60) { pdhGpu.Dispose(); pdhGpu = null; motoresUlt = null; }
        double m3 = 0; if (motoresUlt != null) motoresUlt.TryGetValue("3D", out m3); if (!hayUso) usoG = Math.Min(100, m3);
        if (g != null) { var mo = new Obj(); if (motoresUlt != null) foreach (var k in motoresUlt) mo[k.Key] = Math.Round(Math.Min(100, k.Value), 1); g["motores"] = mo; if (!hayUso && pdhGpu != null) g["uso"] = Math.Round(usoG); if (dentro || g.N("vramMB") == null) g["vramMB"] = memGpu; d["gpu"] = g; }

        // ---------- FPS: PresentMon solo mientras algo usa la gráfica de verdad ----------
        if (partida != null || (usoG >= 10 && JuegoDelante())) { gpuBaja = t0; if (Admin || Config.B("pruebas")) Marcos.Encender(); else Marcos.Estado = "sin-permiso"; }
        else if (Marcos.EnMarcha && (t0 - gpuBaja).TotalSeconds > 60) Marcos.Apagar();
        var cand = Marcos.EnMarcha ? Marcos.Candidatos() : new List<Candidato>();
        tiempos["grafica"] = cr.ElapsedMilliseconds; cr.Restart();

        // ---------- procesos ----------
        if (pesada) { LeerGrupos(gpuPid, quiereMotor, vis); gruposT = t0; Muestrear(t0); }
        if (vis)
        {
            var lp = new List<object>(grupos.Count);
            foreach (var x in grupos) lp.Add(new Obj("nombre", x.Nombre, "cpu", Math.Round(x.Cpu, 1), "ramMB", Math.Round(x.Ram / 1048576), "ioKB", Math.Round(x.Io / 1024), "gpu", Math.Round(Math.Min(100, x.Gpu), 1), "n", x.N, "redKB", Math.Round((x.RedB + x.RedS) / 1024, 1)));
            d["procesos"] = lp; d["redProc"] = redProc;
        }
        Func<string, double> gpuDe = n => { foreach (var x in grupos) if (string.Equals(x.Nombre, n, StringComparison.OrdinalIgnoreCase)) return Math.Round(Math.Min(100, x.Gpu), 1); return 0; };
        var fps = new Obj("estado", Marcos.Estado, "error", Marcos.Error); double? fpsV = null; d["fps"] = fps; fpsUlt = null;
        if (cand.Count > 0)
        {
            // el juego es la aplicación que presenta fotogramas y más usa la gráfica (los navegadores también presentan)
            Candidato mj = null; double mv = -1; foreach (var x in cand) { double v = gpuDe(x.Nombre) * 1000 + x.Fps; if (v > mv) { mv = v; mj = x; } }
            fpsUlt = mj; fpsV = Util.R(mj.Fps); fps["juego"] = mj.Nombre; fps["fps"] = fpsV; fps["ms"] = Util.R(mj.Ms, 2); fps["bajo1"] = Util.R(mj.Bajo1);
            cand.Sort((a, b) => b.Fps.CompareTo(a.Fps)); var la = new List<object>(); for (int i = 0; i < cand.Count && i < 6; i++) la.Add(new Obj("nombre", cand[i].Nombre, "fps", Math.Round(cand[i].Fps), "gpu", gpuDe(cand[i].Nombre))); fps["apps"] = la;
        }
        tiempos["procesos"] = cr.ElapsedMilliseconds; cr.Restart();

        // ---------- sensores ----------
        if (pesada) Sens.Leer(vis);
        double? tCpu = null; foreach (var re in new[] { "Tctl", "Package", "" }) { if (tCpu != null) break; foreach (var t in Sens.Temps) if (t.S("tipo") == "cpu" && t.S("nombre").IndexOf(re, StringComparison.OrdinalIgnoreCase) >= 0) { tCpu = t.N("valor"); break; } }
        var salud = Sens.Salud.Count > 0 ? CorregirSalud(Sens.Salud) : null;
        d["temps"] = Sens.Temps; d["ventiladores"] = Sens.Vent; d["lhm"] = Sens.Ok; d["sensores"] = Sens.Fuente; d["admin"] = Admin; d["saludDiscos"] = salud; Salud = salud;
        cpu["temp"] = tCpu; cpu["vatios"] = Sens.CpuW; cpu["vcore"] = Sens.Vcore;
        tiempos["sensores"] = cr.ElapsedMilliseconds; cr.Restart();

        // ---------- consumo, histórico, partida y avisos ----------
        double? gT = g == null ? null : g.N("temp"), gU = g == null ? null : g.N("uso"), gW = g == null ? null : g.N("vatios");
        double pcW = Consumo(d, t0, S.Uso, dentro ? 0 : gW ?? 0); if (pesada) AnotarDia(t0, S.Uso, tCpu, gT, gU, pcW);
        Partida(d, t0, cand, gpuDe, tCpu, gT, gU, ramUso, pcW, lat);
        RevisarAvisos(t0, tCpu, gT, S.Uso, gU, ramUso, pingMs, salud);
        d["vigilando"] = !vis;
        d["sucesos"] = new Obj("nivel", Ayu.Texto("sucesosNivel"), "t", Ayu.Crudo("sucesosT"), "resumen", Ayu.Texto("sucesosResumen")); d["smart"] = new Obj("nivel", Ayu.Texto("smartNivel"), "t", Ayu.Crudo("smartT"));
        d["act"] = new Obj("t", Ayu.Crudo("actT"), "n", Ayu.Crudo("actPendientes"), "ocupado", Ayu.Vivo && Ayu.Valor("actOcupado") == "true");
        d["avisoUlt"] = AvisoUlt; d["avisosN"] = avisos.Count; d["partidasN"] = partidas.Count;
        Historial(Util.Ms(t0) / 1000, new double?[] { Util.R(S.Uso), tCpu, gU, gT, gW, ramUso, Util.R(baja), Util.R(sube), Util.R(lee, 2), Util.R(esc, 2), pingMs, Math.Round(pcW), fpsV, pingJ });
        if ((t0 - ultGuardado).TotalSeconds >= (vis ? 60 : 300) || ultGuardado > t0) { ultGuardado = t0; GuardarTodo(); RevisarDesgaste(t0); }
        tiempos["resto"] = cr.ElapsedMilliseconds; d["msMedida"] = (int)(DateTime.Now - t0).TotalMilliseconds; d["tiempos"] = tiempos;
        d["yo"] = new Obj("cpu", yoCpu, "ramMB", Math.Round(yoRam / 1048576), "ayudante", Ayu.Vivo);
        lock (cDatos) { ultimo = d; serie++; completa = vis; }
        vuelta++;
    }
    // solo si la aplicación que tienes delante no es el navegador ni el escritorio: un vídeo también usa la gráfica
    bool JuegoDelante() { string f = PrimerPlano(); return f != null && !NO_JUEGOS.Contains(f); }
    SortedDictionary<string, double> motoresUlt; Candidato fpsUlt; public volatile List<object> Salud;

    // la gráfica que más memoria tiene ocupada; a la integrada se le suma la que coge prestada del PC
    public static double? MemoriaGrafica(List<KeyValuePair<string, double>> propia, List<KeyValuePair<string, double>> prestada)
    {
        double? m = null; foreach (var k in propia) { double v = k.Value; if (prestada != null) foreach (var p in prestada) if (p.Key == k.Key) v += p.Value; m = Util.MaxN(m, v); }
        return m == null ? (double?)null : Math.Round(m.Value / 1048576);
    }
    static bool Motor(string k, out int pid, out string tipo)   // pid_1234_luid_..._engtype_3D
    {
        pid = 0; tipo = null; if (!k.StartsWith("pid_", StringComparison.Ordinal)) return false; int i = 4; while (i < k.Length && k[i] >= '0' && k[i] <= '9') pid = pid * 10 + (k[i++] - '0');
        int j = k.IndexOf("engtype_", i, StringComparison.Ordinal); if (i == 4 || j < 0) return false; tipo = string.Intern(k.Substring(j + 8)); return tipo.Length > 0;
    }
    static List<object> LeerUnidades()
    {
        var l = new List<object>();
        foreach (var u in DriveInfo.GetDrives())
            try { if (u.DriveType == DriveType.Fixed && u.IsReady) l.Add(new Obj("letra", u.Name.Substring(0, 2), "nombre", u.VolumeLabel, "sistema", u.DriveFormat, "totalGB", Math.Round(u.TotalSize / 1073741824.0), "libreGB", Math.Round(u.TotalFreeSpace / 1073741824.0, 1))); } catch { }
        return l;
    }

    void LeerGrupos(Dictionary<int, Dictionary<string, double>> gpuPid, bool hayGpu, bool vis)
    {
        var g = new Dictionary<string, Grupo>(StringComparer.OrdinalIgnoreCase); int yo = Programa.Pid; double cpuYo = 0, ramYo = 0; int pa = Ayu.Pid;
        lock (S)
        {
            if (!S.LeerProcesos()) return;
            foreach (var p in S.Procesos)
            {
                if (p.Pid == 0) continue;
                Grupo x; if (!g.TryGetValue(p.Nombre, out x)) g[p.Nombre] = x = new Grupo { Nombre = p.Nombre };
                x.Cpu += p.DCpu / Sistema.Nucleos; x.Ram += p.Ram; x.Io += p.DIo; x.N++; if (p.Pid == yo || p.Pid == pa) { cpuYo += p.DCpu / Sistema.Nucleos; ramYo += p.Ram; }
            }
            if (S.SegProc > 0) yoCpu = Math.Round(cpuYo, 2); yoRam = ramYo;
            foreach (var kv in gpuPid) { string n = S.NombreDe(kv.Key); Grupo x; if (n == null || !g.TryGetValue(n, out x)) continue; double m = 0; foreach (var v in kv.Value.Values) if (v > m) m = v; x.Gpu += m; }
            if (RedP != null && RedP.Viva)
            {
                double seg; var r = RedP.Leer(out seg); if (seg <= 0) seg = 1; var ahora = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in r)
                {
                    string n = kv.Key <= 4 ? "System" : S.NombreDe(kv.Key) ?? "(programa ya cerrado)"; double[] a, t; if (!ahora.TryGetValue(n, out a)) ahora[n] = a = new double[2]; if (!redTot.TryGetValue(n, out t)) redTot[n] = t = new double[2];
                    a[0] += kv.Value[0] / seg; a[1] += kv.Value[1] / seg; t[0] += kv.Value[0]; t[1] += kv.Value[1];
                }
                foreach (var kv in ahora) { Grupo x; if (g.TryGetValue(kv.Key, out x)) { x.RedB = kv.Value[0]; x.RedS = kv.Value[1]; } }
                if (vis)
                {
                    // los que más gastan ahora primero; después, los que más han gastado en la sesión
                    var orden = new List<KeyValuePair<string, double[]>>(redTot); Func<string, double> ya = n => { double[] a; return ahora.TryGetValue(n, out a) ? (a[0] + a[1]) * 1e6 : 0; };
                    orden.Sort((a, b) => (ya(b.Key) + b.Value[0] + b.Value[1]).CompareTo(ya(a.Key) + a.Value[0] + a.Value[1])); var apps = new List<object>();
                    for (int i = 0; i < orden.Count && i < 15; i++) { double[] a; if (!ahora.TryGetValue(orden[i].Key, out a)) a = new double[2]; var t = orden[i].Value; apps.Add(new Obj("nombre", orden[i].Key, "bajaKB", Math.Round(a[0] / 1024, 1), "subeKB", Math.Round(a[1] / 1024, 1), "totBajaMB", Math.Round(t[0] / 1048576, 1), "totSubeMB", Math.Round(t[1] / 1048576, 1))); }
                    redProc = new Obj("ok", true, "error", RedP.Error, "desde", redDesde, "eventos", RedP.Eventos, "todos", RedP.Todos, "apps", apps);
                }
            }
            else redProc = new Obj("ok", false, "error", RedP == null ? "" : RedP.Error, "desde", redDesde, "apps", new List<object>());
        }
        if (!hayGpu) foreach (var v in grupos) { Grupo x; if (v.Gpu > 0 && vis && g.TryGetValue(v.Nombre, out x)) x.Gpu = v.Gpu; }
        var l = new List<Grupo>(g.Values); l.Sort((a, b) => Peso(b).CompareTo(Peso(a))); grupos = l;
    }
    static double Peso(Grupo x) { return x.Cpu * 50 + x.Ram / 1048576 / 20 + x.Gpu * 20; }

    // Algunos SSD (Kingston A400 con firmware SBFKT) dan 0 horas y 0 % de vida en la biblioteca de sensores: 0 horas es imposible,
    // así que valen los datos de smartctl y, si aún no los hay, no se enseña nada.
    List<object> CorregirSalud(List<Obj> l)
    {
        var r = new List<object>(); var mapa = Json.LeerObj(Ayu.Valor("smartctl"));
        foreach (var s in l)
        {
            if (s.N("horas") == null || s.D("horas") > 0) { r.Add(s); continue; }
            var o = new Obj("dispositivo", s.S("dispositivo"), "num", s.V("num"), "modelo", s.S("modelo")); var c = mapa == null ? null : mapa.O(s.S("num")); if (c != null) foreach (var k in c) if (k.Value != null) o[k.Key] = k.Value; r.Add(o);
        }
        return r;
    }

    // ---------- antena Starlink, con la sección Conexión cerrada (abierta, lo hace su módulo) ----------
    Obj starlink; DateTime antT = DateTime.MinValue, antHist = DateTime.MinValue; int antFallos, antOcupada; readonly HashSet<int> antAlertas = new HashSet<int>();
    static readonly Dictionary<int, string> ALERTAS = new Dictionary<int, string> { { 1, "los motores de la antena están atascados" }, { 2, "la antena va más lenta por calor" }, { 3, "la antena se ha apagado por calor" }, { 4, "el mástil no está vertical" }, { 5, "la antena está en una ubicación distinta a la registrada" }, { 6, "el cable de la antena negocia una velocidad baja" }, { 10, "la fuente de la antena va más lenta por calor" } };
    object Starlink(DateTime t0, bool vis)
    {
        if (Ayu.Corre("conexion") && Ayu.Valor("conexResumen") != null) return Ayu.Crudo("conexResumen");
        if (Config.B("sinStarlink")) return null;
        double cada = antFallos > 3 ? 600 : vis ? 15 : 60;   // sin antena en la red se mira cada 10 min
        if (Math.Abs((t0 - antT).TotalSeconds) >= cada && Interlocked.CompareExchange(ref antOcupada, 1, 0) == 0)
        {
            antT = t0; bool h = Math.Abs((t0 - antHist).TotalMinutes) >= 5;
            ThreadPool.QueueUserWorkItem(x =>
            {
                try
                {
                    var e = Antena.Estado(2500); if (e == null) throw new Exception("respuesta vacía"); var al = (int[])e["alertas"];
                    foreach (int n in al) if (antAlertas.Add(n) && ALERTAS.ContainsKey(n)) Avisar("starlink" + n, "Starlink: " + ALERTAS[n] + ".");
                    antAlertas.RemoveWhere(n => Array.IndexOf(al, n) < 0); antFallos = 0;
                    starlink = new Obj("latMs", e["latMs"], "perdida", e["perdida"], "obstruido", e["obstruido"], "alertas", al.Length);
                    if (h && !Ayu.Corre("conexion")) { var hi = Antena.Historial(4000); if (hi != null) { antHist = DateTime.Now; AnotarCortes((Dictionary<string, object>[])hi["cortes"]); } }
                }
                catch { if (++antFallos >= 3) starlink = null; }
                finally { Interlocked.Exchange(ref antOcupada, 0); }
            });
        }
        return starlink;
    }
    public List<object> AlertasAntena { get { var l = new List<object>(); try { foreach (int n in antAlertas) l.Add(n); } catch (InvalidOperationException) { } return l; } }
    // registro de cortes de la antena (90 días): ella solo guarda los de desde que se encendió
    void AnotarCortes(Dictionary<string, object>[] cortes)
    {
        string f = Datos("starlink-cortes.json"); var r = new SortedDictionary<long, double>(); string ant = Util.Leer(f);
        if (ant != null) { try { foreach (var x in (List<object>)Json.Leer(ant)) { var o = (Obj)x; r[(long)o.D("i")] = o.D("d"); } } catch { try { File.Copy(f, f + ".roto", true); } catch { } } }
        int nuevos = 0; foreach (var c in cortes) { long i = (long)Math.Round(Convert.ToDouble(c["inicioMs"]) / 1000) * 1000; if (i <= 0 || r.ContainsKey(i)) continue; r[i] = Math.Round(Convert.ToDouble(c["durS"]), 1); nuevos++; }
        if (nuevos == 0) return; long lim = Util.MsAhora() - 90L * 86400000; var l = new List<object>(); foreach (var k in r) if (k.Key >= lim) l.Add(new Obj("i", k.Key, "d", k.Value)); Util.IntentaGuardar(f, Json.Texto(l));
    }
}
