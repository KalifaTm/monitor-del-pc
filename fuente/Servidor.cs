// La página y su API en http://localhost:7780 (solo este PC). Las acciones van por POST y con la clave de la sesión, que
// solo conoce la página: ninguna web abierta en el navegador puede pedir nada.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

public sealed class Servidor
{
    readonly Nucleo N; readonly HttpListener h = new HttpListener(); readonly string clave = Guid.NewGuid().ToString("N"); readonly ManualResetEvent fin = new ManualResetEvent(false); public bool Apagado;
    static readonly HashSet<string> ACCIONES = new HashSet<string> { "/api/apagar", "/api/avisos/borrar", "/api/sucesos/actualizar", "/api/matar", "/api/energia/activar", "/api/modojuego", "/api/inicio/cambiar", "/api/limpieza/medir", "/api/limpieza/limpiar", "/api/espacio/hacer", "/api/discos/hacer", "/api/abrir-carpeta", "/api/actualizaciones/comprobar", "/api/conexion/hacer", "/api/seguridad/hacer", "/api/optimizacion/hacer" };
    static readonly HashSet<string> PROTEGIDOS = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "System", "Idle", "Registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso", "svchost", "dwm", "fontdrvhost", "Memory Compression", "sihost", "MsMpEng", "NisSrv", "SecurityHealthService", "spoolsv", "audiodg", "conhost", "WUDFHost", "dasHost" };
    public Servidor(Nucleo n, int puerto) { N = n; h.Prefixes.Add("http://localhost:" + puerto + "/"); h.IgnoreWriteExceptions = true; }
    public void Abrir() { h.Start(); var t = new Thread(Atender, 256 * 1024) { IsBackground = true, Name = "web" }; t.Start(); }
    public void Esperar() { fin.WaitOne(); }
    public void Salir() { fin.Set(); }
    public void Cerrar() { try { h.Close(); } catch { } }
    void Atender()
    {
        while (h.IsListening)
        {
            HttpListenerContext x; try { x = h.GetContext(); } catch { if (!h.IsListening || !N.Seguir) return; Thread.Sleep(200); continue; }
            ThreadPool.QueueUserWorkItem(o => { try { Responder((HttpListenerContext)o); } catch { try { ((HttpListenerContext)o).Response.Abort(); } catch { } } }, x);
        }
    }
    static string Cuerpo(HttpListenerContext x)
    {
        if (x.Request.ContentLength64 > 4000000) throw new Exception("petición demasiado grande");
        using (var r = new StreamReader(x.Request.InputStream, Encoding.UTF8)) { var b = new char[8192]; var s = new StringBuilder(); int n; while ((n = r.Read(b, 0, b.Length)) > 0) { s.Append(b, 0, n); if (s.Length > 4000000) throw new Exception("petición demasiado grande"); } return s.ToString(); }
    }
    static Obj J(string t) { if (string.IsNullOrWhiteSpace(t)) return new Obj(); var o = Json.Leer(t) as Obj; if (o == null) throw new Exception("petición no válida"); return o; }
    const string OK = "{\"ok\":true}";

    void Responder(HttpListenerContext x)
    {
        string ruta = x.Request.Url.AbsolutePath, met = x.Request.HttpMethod, tipo = "application/json; charset=utf-8", r = null; int cod = 200; byte[] bytes = null; bool apagar = false;
        try
        {
            bool accion = ACCIONES.Contains(ruta) || (ruta == "/api/reglas" && met == "POST");
            if (accion && (met != "POST" || x.Request.Headers["X-Pcmon-Clave"] != clave)) { cod = 403; r = "{\"error\":\"sin permiso: recarga la ventana del monitor\"}"; }
            else r = Ruta(x, ruta, met, accion ? Cuerpo(x) : null, ref cod, ref tipo, ref bytes, ref apagar);
        }
        catch (Exception e) { cod = 400; r = Json.Texto(new Obj("error", e.Message)); }
        if (bytes == null) bytes = Encoding.UTF8.GetBytes(r ?? "{}");
        x.Response.StatusCode = cod; x.Response.ContentType = tipo; x.Response.Headers["Cache-Control"] = "no-store"; x.Response.ContentLength64 = bytes.Length;
        if (met != "HEAD") x.Response.OutputStream.Write(bytes, 0, bytes.Length); x.Response.Close();
        if (apagar) { Apagado = true; fin.Set(); }
    }

    string Ruta(HttpListenerContext x, string ruta, string met, string c, ref int cod, ref string tipo, ref byte[] bytes, ref bool apagar)
    {
        var A = N.Ayu; Obj b; string t, r;
        switch (ruta)
        {
            case "/api/datos": return N.PedirDatos(x.Request.QueryString["s"], x.Request.QueryString["o"] == "1");
            case "/api/info": if (N.Info.Length <= 2) A.Pedir("info", "fijos", 8000); return N.Info;
            case "/api/historial": return N.HistorialJson();
            case "/api/historico": return N.HistoricoJson;
            case "/api/avisos": return N.AvisosJson;
            case "/api/avisos/borrar": N.BorrarAvisos = true; N.Despierta(); return OK;
            case "/api/partidas": return N.PartidasJson;
            case "/api/ventiladores": return N.VentJson;
            case "/api/red/cortes": return N.Son.CortesJson;
            case "/api/cerrada": N.VentanaCerrada(); return OK;   // la ventana avisa al cerrarse
            case "/api/reglas":
                if (met == "POST") { N.Reglas = J(c); Util.Guardar(N.Datos("reglas.json"), c); }
                return N.Reglas == null ? "null" : Json.Texto(N.Reglas);

            case "/api/matar": return Json.Texto(Matar(J(c).S("nombre")));
            case "/api/energia": return Json.Texto(new Obj("planes", Energia.Planes(), "planJuego", N.ModoJuego.S("plan") ?? Energia.Rendimiento(), "modoJuego", N.ModoJuego, "enPartida", N.ModoJuegoEstado, "prioJuego", N.PrioJuego, "admin", N.Admin));
            case "/api/energia/activar": Energia.Activar(J(c).S("guid")); return OK;
            case "/api/modojuego":
                b = J(c); t = b.S("plan"); N.ModoJuego = new Obj("on", b.B("on"), "plan", string.IsNullOrEmpty(t) ? null : t, "pesados", b.B("pesados"), "prioridad", b.B("prioridad"));
                Util.Guardar(N.Datos("modojuego.json"), Json.Texto(N.ModoJuego)); return OK;
            case "/api/inicio": cod = A.Llamar("nada", "Inicio-Lista", null, out r); return r;
            case "/api/inicio/cambiar": cod = A.Llamar("nada", "Inicio-Cambiar", c, out r); return r;

            case "/api/sucesos": return A.Valor("sucesosJson") ?? A.Pedir("sucesosJson", "sucesos", 8000) ?? "{}";
            case "/api/smart": return A.Valor("smartJson") ?? A.Pedir("smartJson", "sucesos", 8000) ?? "{\"discos\":[]}";
            case "/api/actualizaciones": return A.Valor("actJson") ?? A.Pedir("actJson", "actualizaciones", 8000) ?? "{}";
            case "/api/sucesos/actualizar": A.Encolar("sucesos", "sucesosPedir", null); return OK;
            case "/api/actualizaciones/comprobar": A.Encolar("actualizaciones", "actPedir", null); return OK;

            case "/api/seguridad": return A.Pedir("segJson", "seguridad", 4000) ?? "{}";
            case "/api/seguridad/hacer":
                b = J(c); t = b.S("tipo") ?? ""; if (Array.IndexOf(new[] { "rapido", "completo", "cancelar", "firmas", "archivo", "mostrar" }, t) < 0) { cod = 400; return "{\"error\":\"acción no válida\"}"; }
                A.Encolar("seguridad", "segPedidos", new Obj("tipo", t, "pid", (int)b.D("pid"), "ruta", b.S("ruta") ?? "")); return OK;

            case "/api/conexion": return A.Pedir("conexJson", "conexion", 6000) ?? "{}";
            case "/api/conexion/hacer":
                b = J(c); t = b.S("tipo") ?? ""; if (Array.IndexOf(new[] { "calidad", "cancelar", "dns", "ponerDns", "deshacerDns", "quitarAhorro", "restaurarAhorro" }, t) < 0) { cod = 400; return "{\"error\":\"acción no válida\"}"; }
                A.Encolar("conexion", "conexPedidos", new Obj("tipo", t, "id", Regex.Replace(b.S("id") ?? "", "[^a-z0-9]", ""))); return OK;

            case "/api/optimizacion": return A.Valor("optJson") ?? A.Pedir("optJson", "optimizacion", 8000) ?? "{}";
            case "/api/optimizacion/hacer":
                b = J(c); t = b.S("tipo") ?? ""; if (Array.IndexOf(new[] { "medir", "modoJuego", "hags", "grabacion", "gpuJava", "trim", "inicioRapido", "abrir", "deshacer" }, t) < 0) { cod = 400; return "{\"error\":\"acción no válida\"}"; }
                if (t != "medir") A.Encolar("optimizacion", "optPedidos", new Obj("tipo", t, "id", Regex.Replace(b.S("id") ?? "", "[^a-z0-9]", ""))); A.Encolar("optimizacion", "optPedir", null); return OK;

            case "/api/limpieza": return A.Pedir("limpiezaJson", "limpieza", 5000) ?? "{\"cats\":[]}";
            case "/api/limpieza/medir": A.Encolar("limpieza", "limpiezaPedidos", new Obj("tipo", "medir")); return OK;
            case "/api/limpieza/limpiar":
                var ids = new List<object>(); foreach (var i in J(c).L("ids")) { var s = i as string; if (s != null && Regex.IsMatch(s, "^[A-Za-z]+$")) ids.Add(s); }
                if (ids.Count > 0) A.Encolar("limpieza", "limpiezaPedidos", new Obj("tipo", "limpiar", "ids", ids)); return Json.Texto(new Obj("ok", ids.Count > 0));

            case "/api/espacio": return A.Pedir("espJson", "espacio", 8000) ?? "{\"estado\":\"nada\"}";
            case "/api/espacio/grandes": return A.Valor("espGrandes") ?? "{}";
            case "/api/espacio/duplicados": return A.Valor("espDup") ?? "{}";
            case "/api/espacio/vacias": return A.Valor("espVacias") ?? "{}";
            case "/api/espacio/registro": return A.Pedir("espRegistro", "espacio", 8000) ?? "{\"lista\":[]}";
            case "/api/espacio/carpeta": cod = A.Llamar("espacio", "Espacio-Carpeta", Json.Texto(new Obj("ruta", x.Request.QueryString["ruta"])), out r); return r;
            case "/api/espacio/hacer": cod = A.Llamar("espacio", "Espacio-Hacer", c, out r, 60000); return r;
            case "/api/discos": return A.Pedir("discosJson", "discos", 5000) ?? "{}";
            case "/api/discos/hacer": cod = A.Llamar("discos", "Discos-Hacer", c, out r); return r;

            case "/api/abrir-carpeta":
                t = J(c).S("ruta") ?? ""; if (!Regex.IsMatch(t, @"^[A-Za-z]:\\") || t.IndexOf('"') >= 0 || !Directory.Exists(t)) { cod = 400; return "{\"error\":\"carpeta no válida\"}"; }
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "\"" + t + (t.EndsWith("\\") ? "\\" : "") + "\"") { UseShellExecute = false }); return OK;
            case "/api/apagar": apagar = true; return OK;
            case "/api/ping": tipo = "text/plain"; return "ok";
            case "/": case "/index.html":
                tipo = "text/html; charset=utf-8"; return File.ReadAllText(Path.Combine(N.Raiz, @"web\monitor.html"), Encoding.UTF8).Replace("__CLAVE__", clave);
            default: cod = 404; return "{\"error\":\"no existe\"}";
        }
    }
    static Obj Matar(string n)
    {
        n = (n ?? "").Trim(); if (n.Length == 0) throw new Exception("falta el nombre"); if (PROTEGIDOS.Contains(n)) throw new Exception(n + " es parte de Windows: cerrarlo puede colgar o reiniciar el PC");
        int ok = 0, mal = 0; foreach (var p in Process.GetProcessesByName(n)) using (p) { if (p.Id == Programa.Pid) continue; try { p.Kill(); ok++; } catch { mal++; } }
        if (ok + mal == 0) throw new Exception("no hay ningún proceso " + n + " en marcha"); return new Obj("ok", true, "cerrados", ok, "fallos", mal);
    }
}
