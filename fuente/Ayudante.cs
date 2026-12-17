// El ayudante: un PowerShell que ejecuta los módulos pesados (seguridad, discos, limpieza, Windows Update...) solo mientras
// se mira su sección o dura su ronda, y luego se cierra y devuelve toda su memoria. Habla por su entrada y salida estándar:
// si el monitor desaparece, se entera al momento y termina con orden lo que tenga entre manos.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

public sealed class Ayudante
{
    readonly Nucleo N; readonly object c = new object(), cEsc = new object(); Process p; StreamWriter entrada; bool cerrando; DateTime cerrandoT; public volatile int Pid;
    readonly HashSet<string> mods = new HashSet<string>(); readonly ConcurrentDictionary<string, long> visto = new ConcurrentDictionary<string, long>(); readonly ConcurrentDictionary<string, string> val = new ConcurrentDictionary<string, string>(); readonly ConcurrentDictionary<string, bool> frescas = new ConcurrentDictionary<string, bool>();
    sealed class Llamada { public readonly ManualResetEventSlim E = new ManualResetEventSlim(); public int Codigo = 504; public string Cuerpo; }
    readonly ConcurrentDictionary<int, Llamada> llamadas = new ConcurrentDictionary<int, Llamada>(); int sigId; volatile bool ocupado;
    static readonly string[] PERSISTE = { "smartJson", "smartT", "smartNivel", "smartctl", "sucesosJson", "sucesosT", "sucesosNivel", "sucesosResumen", "actJson", "actT", "actPendientes", "optJson", "optResumen", "discosJson", "limpiezaJson", "segResumen" };
    static readonly Dictionary<string, string> SECCIONES = new Dictionary<string, string> { { "seguridad", "seguridad" }, { "limpieza", "limpieza" }, { "espacio", "espacio" }, { "duplicados", "espacio" }, { "discos", "discos" }, { "velocidad", "discos" }, { "actualizaciones", "actualizaciones" }, { "optimizacion", "optimizacion" }, { "sucesos", "sucesos" }, { "conexion", "conexion" } };
    public Func<ProcessStartInfo> Lanzador;   // solo para las pruebas
    public Ayudante(Nucleo n) { N = n; var o = Json.LeerObj(Util.Leer(N.Datos(@"cache\ayudante.json"))); if (o != null) { foreach (var k in PERSISTE) { string g = o.S(k); if (g != null && Json.Vale(g)) val[k] = g; } if (o.O("rondas") != null) foreach (var r in o.O("rondas")) ultRonda[r.Key] = Json.Num(r.Value) ?? 0; }
        else foreach (var k in new[] { new[] { "smart", "smart" }, new[] { "sucesos", "sucesos" }, new[] { "actualizaciones", "act" } })   // datos traídos de la versión anterior
            { string t = Util.Leer(N.Datos(@"cache\" + k[0] + ".json")); var j = Json.LeerObj(t); if (j == null) continue; val[k[1] + "Json"] = Json.Texto(j); if (j.V("t") != null) val[k[1] + "T"] = Json.Texto(j.V("t")); if (j.V("nivel") != null) val[k[1] + "Nivel"] = Json.Texto(j.V("nivel")); }
        sigRonda = Tic + (N.Info.Length > 2 ? 45000 : 1000); }   // la primera vez en un PC, cuanto antes
    static long Tic { get { return Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency; } }
    public bool Vivo { get { return Pid != 0; } }
    public string Valor(string k) { string v; return val.TryGetValue(k, out v) ? v : null; }
    public Crudo Crudo(string k) { string v = Valor(k); return v == null ? null : new Crudo(v); }
    public string Texto(string k) { string v = Valor(k); if (v == null) return null; try { return Json.Leer(v) as string; } catch { return null; } }
    public bool Corre(string mod) { lock (c) return Pid != 0 && mods.Contains(mod); }
    void Persistir() { var o = new Obj(); foreach (var k in PERSISTE) { string v = Valor(k); if (v != null) o[k] = v; } var r = new Obj(); lock (c) foreach (var x in ultRonda) r[x.Key] = x.Value; o["rondas"] = r; Util.IntentaGuardar(N.Datos(@"cache\ayudante.json"), Json.Texto(o)); }

    // ---- arrancar y hablar ----
    bool hablo; int fallos; long noAntes;   // si muere sin decir nada (un antivirus, PowerShell bloqueado), se espera cada vez más antes de repetir
    bool Arrancar()   // con el cerrojo c
    {
        if (Tic < noAntes) return false; hablo = false;
        mods.Clear(); frescas.Clear(); ocupado = false; cerrando = false;
        var i = Lanzador != null ? Lanzador() : new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + Path.Combine(N.DirMod, "ayudante.ps1") + "\" -Raiz \"" + N.Raiz + "\" -Datos \"" + N.DirDatos + "\"");
        i.UseShellExecute = false; i.CreateNoWindow = true; i.RedirectStandardInput = true; i.RedirectStandardOutput = true; i.StandardOutputEncoding = new UTF8Encoding(false); i.WorkingDirectory = N.Raiz;
        try
        {
            var q = Process.Start(i); p = q; try { q.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
            entrada = new StreamWriter(q.StandardInput.BaseStream, new UTF8Encoding(false)) { AutoFlush = true }; Pid = q.Id;
            var t = new Thread(() => Escuchar(q), 256 * 1024) { IsBackground = true, Name = "ayudante" }; t.Start();
            Pon("admin", N.Admin); Pon("discoNombre", N.DiscoNombres); Pon("juegoNombre", juegoEnviado = N.JuegoNombre); Pon("saludDiscos", N.Salud); Pon("puerta", N.Puerta); Pon("smartJson", Valor("smartJson")); Pon("limpiezaPrevio", Valor("limpiezaJson")); Pon("alertasAntena", N.AlertasAntena); return true;
        }
        catch (Exception e) { N.Anota("no arranca el ayudante: " + e.Message); Pid = 0; p = null; return false; }
    }
    void Enviar(Obj o) { string t = Json.Texto(o); lock (cEsc) { var e = entrada; if (e == null) return; try { e.WriteLine(t); } catch { } } }
    void Pon(string k, object v) { Enviar(new Obj("m", "pon", "k", k, "v", v)); }
    void Escuchar(Process q)
    {
        try { string l; while ((l = q.StandardOutput.ReadLine()) != null) if (l.Length > 1 && l[0] == '\u0001') try { Linea(l); } catch (Exception e) { N.Anota("ayudante: " + e.Message); } } catch { }
        try { q.WaitForExit(); } catch { }
        lock (c)
        {
            if (!cerrando && N.Seguir) { N.Anota("el ayudante se ha cerrado solo (código " + Codigo(q) + ")"); if (hablo) fallos = 0; else { fallos++; if (fallos >= 2) noAntes = Tic + Math.Min(600000, 5000L << Math.Min(fallos, 8)); } }
            if (p == q) { p = null; entrada = null; Pid = 0; mods.Clear(); frescas.Clear(); ocupado = false; cerrando = false; rondaAhora = null; }
        }
        foreach (var k in llamadas) k.Value.E.Set();
        // lo que solo existe con el ayudante en marcha
        foreach (var k in new[] { "espJson", "espGrandes", "espDup", "espVacias", "espRegistro", "segJson", "conexJson", "conexResumen", "actOcupado" }) { string x; val.TryRemove(k, out x); }
        foreach (var k in new[] { "discosJson", "limpiezaJson" }) { var o = Json.LeerObj(Valor(k)); if (o != null && o.V("ocupado") != null) { o["ocupado"] = null; val[k] = Json.Texto(o); } }
        Persistir(); q.Dispose();
    }
    static string Codigo(Process q) { try { return q.ExitCode.ToString(); } catch { return "?"; } }
    void Linea(string l)
    {
        int j = l.IndexOf('\t'); if (j < 0) return; hablo = true; fallos = 0; string k = l.Substring(1, j - 1), v = l.Substring(j + 1);
        switch (k)
        {
            case "aviso": var a = Json.LeerObj(v); if (a != null && a.S("texto") != null) N.Avisar(a.S("k") ?? "ayudante", a.S("texto")); break;
            case "ocupado": ocupado = v == "true"; break;
            case "listo": lock (c) { ultRonda[v] = Util.MsAhora(); if (rondaAhora == v) { rondaAhora = null; N.Despierta(); } } break;
            case "info": N.PonerInfo(v); frescas[k] = true; break;
            case "error": N.Anota("módulo " + v); break;
            case "resp": int x = v.IndexOf('\t'), y = v.IndexOf('\t', x + 1), id = int.Parse(v.Substring(0, x)); Llamada ll; if (llamadas.TryGetValue(id, out ll)) { ll.Codigo = int.Parse(v.Substring(x + 1, y - x - 1)); ll.Cuerpo = v.Substring(y + 1); ll.E.Set(); } break;
            default: if (v.Length < 20000 && !Json.Vale(v)) { N.Anota("ayudante: " + k + " no es JSON válido"); break; } val[k] = v; frescas[k] = true; break;
        }
    }
    // módulo en marcha (arranca el ayudante si hace falta)
    bool Asegurar(string mod)
    {
        for (int i = 0; i < 200 && N.Seguir; i++)
        {
            lock (c) { if (!cerrando) { if (Pid == 0 && !Arrancar()) return false; if (mod != "nada" && mods.Add(mod)) { if (mod == "optimizacion") medirOpt = true; Enviar(new Obj("m", "modulo", "n", mod)); } return true; } }
            Thread.Sleep(50);   // se está cerrando: se espera a que acabe y se abre otro
        }
        return false;
    }
    void Mirar(string mod) { visto[mod] = Tic; if (mod == "conexion") Pon("conexVista", Util.MsAhora()); else if (mod == "seguridad") Pon("segVista", Util.MsAhora()); }
    // valor de un módulo, esperando a que lo publique si acaba de arrancar
    public string Pedir(string k, string mod, int espera)
    {
        if (!Asegurar(mod)) return Valor(k); if (mod != "fijos") Mirar(mod); long fin = Tic + espera;
        while (!frescas.ContainsKey(k) && Tic < fin && Vivo && N.Seguir) Thread.Sleep(30);
        return Valor(k);
    }
    public int Llamar(string mod, string f, string cuerpo, out string resp, int espera = 20000)
    {
        resp = "{\"error\":\"el ayudante no responde: prueba otra vez\"}"; int id = Interlocked.Increment(ref sigId); var l = new Llamada(); llamadas[id] = l;
        try
        {
            if (!Asegurar(mod)) return 503; if (mod != "nada") Mirar(mod); Enviar(new Obj("m", "acc", "id", id, "f", f, "c", cuerpo)); long fin = Tic + espera;
            while (!l.E.Wait(200) && Tic < fin && N.Seguir && Vivo) { }
            if (l.Cuerpo != null) resp = l.Cuerpo; return l.Codigo;
        }
        finally { Llamada x; llamadas.TryRemove(id, out x); }
    }
    public void Encolar(string mod, string cola, Obj pedido) { if (Asegurar(mod)) { Mirar(mod); Enviar(new Obj("m", "cola", "k", cola, "v", pedido)); } }
    public void Poner(string k, object v) { Pon(k, v); }

    // ---- ronda de vigilancia: los módulos que avisan de algo, de uno en uno y con prioridad baja ----
    // cada cuántos minutos se repite cada módulo aunque nadie mire (solo si está al caer algo se arranca el ayudante)
    static readonly Dictionary<string, int> CADA = new Dictionary<string, int> { { "fijos", 1440 }, { "seguridad", 30 }, { "sucesos", 60 }, { "actualizaciones", 180 }, { "optimizacion", 360 }, { "discos", 1440 } };
    readonly Dictionary<string, double> ultRonda = new Dictionary<string, double>(); long sigRonda, rondaT, optT; readonly Queue<string> ronda = new Queue<string>(); string rondaAhora, juegoEnviado; bool medirOpt;
    public void RondaYa() { lock (c) ultRonda.Clear(); sigRonda = 0; }
    public void Revisar()   // en cada vuelta de medida
    {
        long t = Tic; string mod = null; bool vis = N.Visible;
        if (vis && N.Seccion != null && SECCIONES.TryGetValue(N.Seccion, out mod))
        {
            // Salud de Windows y Actualizaciones guardan lo último: solo se repiten si tiene más de 10 min
            bool hace = true; string kT = mod == "sucesos" ? "sucesosT" : mod == "actualizaciones" ? "actT" : null; if (kT != null && !Corre(mod)) { var v = Json.Num(Valor(kT) == null ? null : Json.Leer(Valor(kT))); hace = v == null || Util.MsAhora() - v > 600000; }
            if (hace && Asegurar(mod)) Mirar(mod);
        }
        if (Vivo && !cerrando)
        {
            string j = N.JuegoNombre; if (j != juegoEnviado) { juegoEnviado = j; Pon("juegoNombre", j); }
            if (Corre("optimizacion") && (medirOpt || t - optT > 60000)) { medirOpt = false; optT = t; Pon("medOpt", N.MedidasOpt()); }
        }
        // con una partida en marcha no se molesta: la ronda espera (como mucho 3 horas)
        if (t >= sigRonda && (N.JuegoNombre == null || t - sigRonda > 3 * 3600000L) && !N.Config.B("sinRondas"))
        {
            sigRonda = t + 60000; double ah = Util.MsAhora(), arr = Util.Ms(Sistema.Arranque), fac = N.Config.N("rondas") ?? 1; bool toca = false;
            lock (c) if (ronda.Count == 0 && rondaAhora == null)
                {
                    var l = new List<string>();
                    foreach (var k in CADA) { double u; ultRonda.TryGetValue(k.Key, out u); double min = u < arr || u > ah ? 1e9 : (ah - u) / 60000; if (min >= k.Value * fac) toca = true; if (min >= k.Value * fac - 10) l.Add(k.Key); }
                    if (toca) foreach (var m in l) ronda.Enqueue(m);
                }
        }
        string sig = null; lock (c) { if (rondaAhora != null && t - rondaT > 300000) { N.Anota("el módulo " + rondaAhora + " no termina su ronda"); rondaAhora = null; } if (rondaAhora == null && ronda.Count > 0) { sig = rondaAhora = ronda.Dequeue(); rondaT = t; } }
        if (sig != null) { if (Corre(sig) || !Asegurar(sig)) lock (c) rondaAhora = null; else if (sig == "optimizacion") { medirOpt = false; optT = t; Pon("medOpt", N.MedidasOpt()); } }
        // cerrar: nadie mira sus secciones desde hace minuto y medio, sin ronda y sin nada a medias
        lock (c)
        {
            if (Pid == 0) return;
            if (cerrando) { if ((DateTime.UtcNow - cerrandoT).TotalSeconds > 900) { N.Anota("el ayudante no se cierra: lo paro"); try { p.Kill(); } catch { } } return; }
            if (rondaAhora != null || ronda.Count > 0 || ocupado || llamadas.Count > 0) return; foreach (var v in visto) if (t - v.Value < 90000) return;
            Cerrar0();
        }
    }
    void Cerrar0() { cerrando = true; cerrandoT = DateTime.UtcNow; Enviar(new Obj("m", "fin")); lock (cEsc) { try { entrada.Close(); } catch { } } }
    public void Terminar()   // al apagar el monitor: se le deja acabar el archivo que tenga entre manos
    {
        Process q; lock (c) { q = p; if (q != null && !cerrando) Cerrar0(); }
        for (int i = 0; i < 400 && Vivo; i++) Thread.Sleep(50);
        Persistir();
    }
}
