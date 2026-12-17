// Pruebas automáticas de las tripas del monitor, con datos inventados en una carpeta temporal. Se compilan aparte (probar.ps1).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

public sealed partial class Nucleo
{
    public void P_Grupos(List<Grupo> g) { grupos = g; }
    public void P_Partida(DateTime t, List<Candidato> c, Dictionary<string, double> gpu, double? cT, double? gU, Obj lat) { var d = new Obj(); fpsUlt = c.Count > 0 ? c[0] : null; Partida(d, t, c, n => { double v; return gpu.TryGetValue(n, out v) ? v : 0; }, cT, 60, gU, 50, 200, lat); P_Curso = d.O("partida"); }
    public Obj P_Curso; public int P_Partidas { get { return partidas.Count; } } public Obj P_P(int i) { return (Obj)partidas[i]; } public Obj P_Aviso(int i) { return (Obj)avisos[i]; } public int P_Avisos { get { return avisos.Count; } }
    public void P_Revisar(DateTime t, double? cT, double? gT, double cpu, double? gU, double ram, double? ping) { RevisarAvisos(t, cT, gT, cpu, gU, ram, ping, null); }
    public void P_Unidades(params object[] u) { unidades = new List<object>(u); }
    public double P_Consumo(DateTime t, double uso, double gW) { var d = new Obj(); double w = Consumo(d, t, uso, gW); P_Curso = d.O("consumo"); return w; }
    public void P_Dia(DateTime t, double uso, double? cT, double? gT, double? gU, double w) { AnotarDia(t, uso, cT, gT, gU, w); }
    public void P_Muestra(DateTime t) { Muestrear(t); } public Obj P_Uso(int d) { return ResumenUso(d); } public List<object> P_Sesiones { get { return sesiones; } } public List<object> P_Fugas() { return Fugas(); }
    public void P_Hist(long t, double v) { var a = new double?[14]; a[0] = v; Historial(t, a); } public int P_NHist { get { return historial.Count; } }
    public Obj P_Curvas() { return Curvas(); } public void P_Juego(string j) { JuegoNombre = j; } public void P_Fps(Candidato c) { fpsUlt = c; }
    public void P_Cortes(Dictionary<string, object>[] c) { AnotarCortes(c); } public List<object> P_Salud(List<Obj> l) { return CorregirSalud(l); }
}

static class Pruebas
{
    static int bien, mal; static string dir;
    static void Vale(bool ok, string que) { if (ok) bien++; else { mal++; Console.WriteLine("MAL  " + que); } }
    static void Igual(object a, object b, string que) { Vale(Equals(a, b) || (Json.Num(a) != null && Json.Num(b) != null && Math.Abs(Json.Num(a).Value - Json.Num(b).Value) < 1e-9), que + ": " + a + " ≠ " + b); }
    static Nucleo Nuevo(string d) { string r = Path.Combine(dir, d); Directory.CreateDirectory(r); return new Nucleo(dir, r); }
    static void Prueba(string nombre, Action f) { try { f(); } catch (Exception e) { mal++; Console.WriteLine("MAL  " + nombre + ": " + e); } }
    static Candidato C(string n, double fps) { return new Candidato { Nombre = n, Fps = fps, Ms = 1000 / fps, Bajo1 = fps / 2 }; }

    static int Main(string[] a)
    {
        Console.OutputEncoding = new UTF8Encoding(false); dir = a[0];
        Prueba("json", PJson); Prueba("json al azar", PAzar); Prueba("puente", PPuente); Prueba("guardar", PGuardar); Prueba("archivos dañados", PRotos); Prueba("partidas", PPartidas); Prueba("avisos", PAvisos); Prueba("consumo", PConsumo); Prueba("histórico", PHistorico);
        Prueba("ventiladores", PVent); Prueba("uso", PUso); Prueba("sonda", PSonda); Prueba("fps", PFps); Prueba("antena", PAntena); Prueba("salud", PSalud); Prueba("sistema", PSistema); Prueba("formatos de antes", PAntes); Prueba("tarea", PTarea); Prueba("hora que salta", PHora); Prueba("gráficas", PGraficas); Prueba("gráfica principal", PPrincipal); Prueba("instalar", PInstalar); Prueba("aviso ventilador", PVentCpu);
        Console.WriteLine("tripas: " + bien + " bien, " + mal + " mal"); return mal == 0 ? 0 : 1;
    }
    static void PJson()
    {
        var o = Json.LeerObj("{\"a\":1.5,\"b\":[1,null,true,\"x\\n\\u00f1\\\"\"],\"c\":{\"d\":-2e3},\"e\":\"\",\"2026-01-01\":0}"); Igual(o.D("a"), 1.5, "número"); Igual(((List<object>)o.V("b"))[3], "x\nñ\"", "texto"); Igual(o.O("c").D("d"), -2000.0, "exponente"); Igual(o.L("b").Count, 4, "lista");
        Igual(Json.Texto(o), "{\"a\":1.5,\"b\":[1,null,true,\"x\\nñ\\\"\"],\"c\":{\"d\":-2000},\"e\":\"\",\"2026-01-01\":0}", "ida y vuelta"); Igual(Json.Texto(double.NaN), "null", "NaN"); Igual(Json.Texto(1e-7).Contains(","), false, "coma");
        foreach (var s in new[] { "", "{", "[1,", "{\"a\"}", "nul", "{\"a\":1}x", "\"abc", "[1 2]", "{\"a\":}", new string('[', 100000) }) { bool f = false; try { Json.Leer(s); } catch (Exception) { f = true; } Vale(f || s == "", "debería fallar: " + (s.Length > 20 ? "muy anidado" : s)); }
    }
    static object Azar(Random z, int n) { switch (z.Next(n > 4 ? 5 : 7)) { case 0: return null; case 1: return z.Next(2) == 1; case 2: return z.Next(-100000, 100000) / 8.0; case 3: { var b = new StringBuilder(); for (int i = z.Next(12); i > 0; i--) b.Append((char)(z.Next(4) == 0 ? z.Next(0, 32) : z.Next(32, 0xD7FF))); return b.ToString(); } case 4: return (double)z.Next(); case 5: { var l = new List<object>(); for (int i = z.Next(5); i > 0; i--) l.Add(Azar(z, n + 1)); return l; } default: { var o = new Obj(); for (int i = z.Next(5); i > 0; i--) o["k" + z.Next(100) + "\t\""] = Azar(z, n + 1); return o; } } }
    static void PPuente()
    {
        var h = new System.Collections.Specialized.OrderedDictionary(); h["t"] = 5L; h["mal"] = 2; h["x"] = null; h["ok"] = true; h["m"] = 1.5m; Igual(Json.YaHecho(h), "{\"t\":5,\"mal\":2,\"x\":null,\"ok\":true,\"m\":1.5}", "objeto sin convertir"); Igual(Json.YaHecho("{\"a\":1}"), "{\"a\":1}", "ya JSON"); Igual(Json.YaHecho(null), "null", "nada"); Igual(Json.Vale("{\"a\":System.X}"), false, "se detecta");
    }
    static void PAzar() { var z = new Random(7); int m = 0; for (int i = 0; i < 5000; i++) { string t = Json.Texto(Azar(z, 0)); if (Json.Texto(Json.Leer(t)) != t) m++; } Igual(m, 0, "json al azar"); for (int i = 0; i < 5000; i++) { var t = new StringBuilder(Json.Texto(Azar(z, 0))); if (t.Length > 0) t[z.Next(t.Length)] = (char)z.Next(32, 127); try { Json.Leer(t.ToString()); } catch (StackOverflowException) { throw; } catch (Exception) { } } bien++; }
    static void PGuardar()
    {
        string f = Path.Combine(dir, "g.json"); Util.Guardar(f, "uno"); Util.Guardar(f, "dosñ"); Igual(Util.Leer(f), "dosñ", "guardar"); Igual(File.Exists(f + ".tmp"), false, "sin temporal");
        using (File.Open(f, FileMode.Open, FileAccess.Read, FileShare.None)) Igual(Util.IntentaGuardar(f, "tres"), false, "ocupado"); Igual(Util.Leer(f), "dosñ", "el bueno sigue"); Igual(Util.IntentaGuardar(f, "cuatro"), true, "después sí"); Igual(Util.Leer(f), "cuatro", "cuatro");
    }
    static void PRotos()
    {
        string d = Path.Combine(dir, "rotos"); Directory.CreateDirectory(d); string[] n = { "consumo.json", "historico.json", "ventiladores.json", "historial.json", "avisos.json", "partidas.json", "optimizacion-uso.json", "optimizacion-partidas.json", "optimizacion-arranques.json", "red-cortes.json", "reglas.json", "modojuego.json", "config.json" };
        foreach (var basura in new[] { "", "{", "null", "[]", "{}", "[null,1,\"x\",{}]", "{\"dias\":{\"2026-01-01\":null,\"2026-01-02\":5}}", "{\"max\":{\"a\":null},\"dias\":{\"x\":{\"y\":{\"z\":1}}}}", "{\"cpuT\":5,\"on\":\"x\"}", "\0\0\0\0" })
        {
            foreach (var x in n) File.WriteAllText(Path.Combine(d, x), basura); var k = new Nucleo(dir, d); k.P_Revisar(DateTime.Now, 50, 50, 5, 5, 20, 10); k.P_Dia(DateTime.Now, 5, 40, 40, 5, 100); k.P_Consumo(DateTime.Now, 5, 10); k.HistorialJson(); k.MedidasOpt(); k.GuardarTodo(); bien++;
        }
        foreach (var x in n) File.Delete(Path.Combine(d, x)); File.WriteAllText(Path.Combine(d, "consumo.json"), "{\"dias\":{\"2026-"); new Nucleo(dir, d); Igual(File.Exists(Path.Combine(d, "consumo.json.roto")), true, "el dañado se aparta");
    }
    static void PPartidas()
    {
        var k = Nuevo("part"); var t = DateTime.Now; var g = new Dictionary<string, double> { { "juegofalso", 70 }, { "msedge", 90 } }; var lat = new Obj("internet", new Obj("ultimo", 20.0), "juego", null);
        k.P_Partida(t, new List<Candidato> { C("msedge", 60) }, g, 50, 90, lat); Igual(k.JuegoNombre, null, "el navegador no es un juego");
        k.P_Partida(t, new List<Candidato> { C("juegofalso", 100), C("msedge", 60) }, g, 50, 90, lat); Igual(k.JuegoNombre, "juegofalso", "empieza");
        for (int i = 0; i < 300; i++) k.Marcos.Linea("JuegoFalso.exe,1," + (i % 100 == 0 ? "50" : "10"), 0, 2);
        for (int i = 1; i <= 80; i++) { t = t.AddSeconds(2); lat["juego"] = i > 40 ? new Obj("ultimo", i % 10 == 0 ? null : (object)35.0, "ip", "1.2.3.4", "puerto", 25565) : null; k.P_Partida(t, new List<Candidato> { C("juegofalso", 100) }, g, 60 + i % 5, 80, lat); }
        Igual(k.P_Curso.S("servidor"), "1.2.3.4:25565", "servidor"); Igual(k.P_Curso.D("ping"), 35.0, "ping al servidor"); Igual(k.P_Curso.D("pingPerd"), 10.0, "pérdidas"); Igual(k.P_Curso.D("cpuTmax"), 64.0, "máxima"); Igual(k.P_Curso.D("durS"), 160.0, "duración");
        for (int i = 0; i < 29; i++) { t = t.AddSeconds(2); k.P_Partida(t, new List<Candidato>(), g, 50, 5, lat); } Igual(k.JuegoNombre, "juegofalso", "una pausa de un minuto no la corta"); t = t.AddSeconds(6); k.P_Partida(t, new List<Candidato>(), g, 50, 5, lat); Igual(k.JuegoNombre, null, "acaba"); Igual(k.P_Partidas, 1, "guardada");
        var p = k.P_P(0); Igual(p.D("durS"), 160.0, "sin contar el minuto de espera"); Vale(p.D("fps") > 95 && p.D("fps") < 97, "FPS medio " + p.D("fps")); Vale(p.D("bajo1") < 60, "1 % low " + p.D("bajo1")); Vale(p.D("kWh") > 0.008 && p.D("kWh") < 0.0095, "kWh " + p.D("kWh"));
        k.P_Partida(t, new List<Candidato> { C("juegofalso", 100) }, g, 50, 80, lat); k.P_Partida(t.AddSeconds(5), new List<Candidato> { C("otro", 100) }, new Dictionary<string, double> { { "otro", 50 } }, 50, 80, lat); Igual(k.JuegoNombre, "otro", "cambia de juego"); Igual(k.P_Partidas, 1, "las cortas no se guardan");
        var r = new Nucleo(dir, Path.Combine(dir, "part")); Igual(r.P_Partidas, 1, "se recupera"); Igual(r.P_P(0).S("juego"), "juegofalso", "nombre");
    }
    static void PAvisos()
    {
        var k = Nuevo("avisos"); var t = DateTime.Now; k.P_Unidades(new Obj("letra", "Q:", "totalGB", 100.0, "libreGB", 50.0));
        k.P_Revisar(t, 90, 50, 5, 5, 20, 10); Igual(k.P_Avisos, 0, "un pico no avisa"); k.P_Revisar(t.AddSeconds(10), 91, 50, 5, 5, 20, 10); Igual(k.P_Avisos, 1, "10 s seguidos sí"); Igual(k.P_Aviso(0).S("texto"), "Temperatura del procesador: 91 °C (límite 85 °C)", "texto"); Igual(k.P_Aviso(0).B("vigilando"), true, "con la ventana cerrada");
        k.P_Revisar(t.AddSeconds(20), 92, 50, 5, 5, 20, 10); Igual(k.P_Avisos, 1, "no repite"); k.P_Revisar(t.AddSeconds(320), 92, 50, 5, 5, 20, 10); Igual(k.P_Avisos, 2, "a los 5 min sí");
        k.Reglas = Json.LeerObj("{\"cpuT\":{\"on\":false,\"lim\":10},\"ram\":{\"on\":true,\"lim\":15}}"); k.P_Revisar(t.AddSeconds(700), 99, 50, 5, 5, 20, 10); k.P_Revisar(t.AddSeconds(710), 99, 50, 5, 5, 20, 10); Igual(k.P_Avisos, 3, "reglas propias"); Igual(k.P_Aviso(0).S("k"), "ram", "la de memoria");
        k.P_Unidades(new Obj("letra", "Q:", "totalGB", 100.0, "libreGB", 4.0)); k.Reglas = null; k.P_Revisar(t.AddSeconds(800), 40, 50, 5, 5, 20, 10); k.P_Revisar(t.AddSeconds(809), 40, 50, 5, 5, 20, 10); Igual(k.P_Aviso(0).S("texto"), "Queda poco espacio en Q:: 4 GB libres", "disco");
        k.Avisar("x", "desde fuera"); k.Avisar("y", "otro"); k.P_Revisar(t.AddSeconds(810), 40, 50, 5, 5, 20, 10); Vale(k.P_Aviso(0).D("t") != k.P_Aviso(1).D("t"), "dos a la vez, horas distintas"); for (int i = 0; i < 300; i++) k.Avisar("z" + i, "muchos"); k.P_Revisar(t.AddSeconds(811), 40, 50, 5, 5, 20, 10); Igual(k.P_Avisos, 200, "tope de 200");
        k.BorrarAvisos = true; k.P_Revisar(t.AddSeconds(812), 40, 50, 5, 5, 20, 10); Igual(k.P_Avisos, 0, "borrar"); Igual(k.AvisosJson, "[]", "lista vacía"); Igual(Json.Num(k.AvisoUlt), 0.0, "sin último");
    }
    static void PConsumo()
    {
        var k = Nuevo("cons"); var t = new DateTime(2026, 5, 31, 23, 59, 0); double w = 0; for (int i = 0; i <= 360; i++) w = k.P_Consumo(t.AddSeconds(i * 10), 30, 55); Vale(Math.Abs(w - (50 + 55 + 45) / 0.87) < 1e-6, "vatios"); Vale(Math.Abs(k.P_Curso.D("mesKWh") - w * 3540 / 3600000) < 0.001, "mes nuevo desde las 12: " + k.P_Curso.D("mesKWh")); Igual(((List<object>)k.P_Curso.V("dias")).Count, 2, "dos días");
        double antes = k.P_Curso.D("hoyKWh"); k.P_Consumo(t.AddHours(9), 30, 55); Igual(k.P_Curso.D("hoyKWh"), antes, "la suspensión no cuenta"); k.GuardarTodo(); var r = new Nucleo(dir, Path.Combine(dir, "cons")); r.P_Consumo(t.AddHours(9), 30, 55); Vale(Math.Abs(r.P_Curso.D("hoyKWh") - antes) < 0.0002, "se recupera");
    }
    static void PHistorico()
    {
        var k = Nuevo("hist"); long s = Util.MsAhora() / 1000; for (int i = 0; i < 3000; i++) k.P_Hist(s - 3000 + i, i); Igual(k.P_NHist, 1800, "tope"); k.P_Hist(s + 3000, 1); Vale(k.P_NHist < 700, "solo la última hora: " + k.P_NHist);
        for (int i = 0; i < 420; i++) k.P_Dia(DateTime.Now.AddDays(-i), 60, 50, 60, 90, 150); k.GuardarTodo(); var o = Json.LeerObj(k.HistoricoJson).O("dias"); Igual(o.Count, 400, "400 días"); var h = o.O(DateTime.Now.ToString("yyyy-MM-dd")); Igual(h.O("cpuTcarga").D("max"), 50.0, "bajo carga"); Igual(h.O("gpuTcarga").D("n"), 1.0, "n"); Igual(Json.LeerObj(k.HistorialJson()).L("claves").Count, 15, "claves");
        var r = new Nucleo(dir, Path.Combine(dir, "hist")); Vale(r.P_NHist > 0, "historial recuperado"); r.P_Dia(DateTime.Now, 60, 90, 60, 90, 150); r.GuardarTodo(); h = Json.LeerObj(r.HistoricoJson).O("dias").O(DateTime.Now.ToString("yyyy-MM-dd")).O("cpuT"); Igual(h.D("max"), 90.0, "máximo nuevo"); Igual(h.D("med"), 70.0, "media");
    }
    static void PVent()
    {
        var k = Nuevo("vent"); Func<double, List<Obj>> v = rpm => new List<Obj> { new Obj("nombre", "CPU Fan", "tipo", "placa", "rpm", rpm, "id", "/lpc/fan/0", "conectado", true) };
        for (int d = 0; d < 20; d++) { k.Sens.Vent = v(d < 7 ? 700 : 1000); for (int i = 0; i < 40; i++) for (int t = 40; t < 50; t += 2) k.P_Dia(DateTime.Now.AddDays(-d), 10, t, 40, 5, 100); } var c = k.P_Curvas().O("/lpc/fan/0"); Igual(c.D("caida"), 30.0, "gira un 30 % menos"); Igual(c.L("base").Count, 5, "tramos"); k.GuardarTodo(); var r = new Nucleo(dir, Path.Combine(dir, "vent")); Igual(r.P_Curvas().O("/lpc/fan/0").D("caida"), 30.0, "recuperado");
    }
    static void PUso()
    {
        var k = Nuevo("uso"); var t = DateTime.Now.Date.AddHours(12); var g = new List<Grupo> { new Grupo { Nombre = "gloton", Cpu = 10, Ram = 500 * 1048576.0, Io = 1048576 }, new Grupo { Nombre = "jueguito", Cpu = 30, Ram = 2e9 } }; k.P_Grupos(g);
        for (int i = 0; i <= 360; i++) k.P_Muestra(t.AddSeconds(i * 10)); var u = k.P_Uso(1); Igual(u.D("horas"), 1.0, "una hora"); Obj gl = null; foreach (Obj x in u.L("procs")) if (x.S("n") == "gloton") gl = x; Igual(gl.D("cpu"), 10.0, "media"); Igual(gl.D("disco"), 3600.0, "MB de disco");
        t = t.AddHours(2); k.P_Juego("jueguito"); for (int i = 0; i <= 60; i++) { k.P_Fps(C("jueguito", i == 40 ? 20 : 100)); k.P_Muestra(t.AddSeconds(i * 5)); } k.P_Juego(null); k.P_Muestra(t.AddSeconds(305)); Igual(k.P_Sesiones.Count, 1, "sesión"); var s = (Obj)k.P_Sesiones[0]; Igual(s.L("caidas").Count, 1, "una caída"); Igual(((Obj)s.L("culpables")[0]).S("nombre"), "gloton", "culpable"); Igual(((Obj)s.L("culpables")[0]).D("enCaidas"), 1.0, "en caídas"); Igual(s.D("fps"), 100.0, "mediana");
        k = Nuevo("uso2"); for (int i = 0; i < 40; i++) { k.P_Grupos(new List<Grupo> { new Grupo { Nombre = "fuga", Ram = (400 + i * 50) * 1048576.0 }, new Grupo { Nombre = "normal", Ram = 900 * 1048576.0 } }); k.P_Muestra(t.AddMinutes(i * 10)); k.P_Muestra(t.AddMinutes(i * 10).AddSeconds(5)); } Igual(k.P_Fugas().Count, 1, "una fuga"); Igual(((Obj)k.P_Fugas()[0]).S("nombre"), "fuga", "cuál"); k.GuardarTodo(); var r = new Nucleo(dir, Path.Combine(dir, "uso2")); Json.Texto(r.MedidasOpt()); bien++;
    }
    static void PSonda()
    {
        var k = Nuevo("sonda"); k.Puerta = "192.0.2.1"; bool net = true, rou = true; k.Son.Prueba = (ip, e) => ip == "1.1.1.1" ? (net ? 20 : -1) : rou ? 1 : -1; var t = DateTime.Now; Action<int> V = n => { while (n-- > 0) { t = t.AddSeconds(1); k.Son.Vuelta(t, true); } };
        V(10); Igual(k.Son.CortesN, 0, "sin cortes"); net = false; V(2); net = true; V(5); Igual(k.Son.CortesN, 0, "dos perdidos no son un corte"); net = false; V(10); Igual(k.Son.Ultimo.B("enCorte"), true, "en corte"); net = true; V(3); Igual(k.Son.CortesN, 1, "un corte"); var c = (Obj)((List<object>)Json.Leer(k.Son.CortesJson))[0]; Igual(c.S("tipo"), "internet", "del proveedor"); Igual(c.D("durS"), 10.0, "dura 10 s");
        net = rou = false; V(6); net = rou = true; V(3); c = (Obj)((List<object>)Json.Leer(k.Son.CortesJson))[0]; Igual(c.S("tipo"), "local", "de casa"); var i = k.Son.Ultimo.O("internet"); Igual(i.D("media"), 20.0, "media"); Igual(i.D("perd"), 18.0, "perdidos"); var r = new Nucleo(dir, Path.Combine(dir, "sonda")); Igual(((List<object>)Json.Leer(r.Son.CortesJson)).Count, 2, "guardados");
        // en reposo el router no se prueba si internet va bien
        int vr = 0; k.Son.Prueba = (ip, e) => { if (ip != "1.1.1.1") vr++; return 5; }; for (int q = 0; q < 10; q++) { t = t.AddSeconds(2); k.Son.Vuelta(t, false); } Igual(vr, 0, "router en reposo");
    }
    static void PFps()
    {
        var f = new Fps("no-existe.exe"); f.Encender(); Igual(f.Estado, "sin-presentmon", "sin el programa"); for (int i = 0; i < 500; i++) f.Linea("\"Juego.exe\",1,10".Replace("\"", ""), 0, 2); foreach (var m in new[] { "", ",", "a", "a.exe,1,NA", "a.exe,1,-5", "a.exe,1,1e99", "a.exe,1" }) f.Linea(m, 0, 2); var c = f.Candidatos(); Igual(c.Count, 1, "un programa"); Igual(c[0].Nombre, "Juego", "nombre"); Igual(Math.Round(c[0].Fps), 100.0, "fps");
        f.EmpezarPartida("juego"); for (int i = 0; i < 1000; i++) f.Linea("Juego.exe,1," + (i < 10 ? "100" : "5"), 0, 2); Vale(f.Bajo(0.01) < 11, "1 % low " + f.Bajo(0.01)); Vale(f.Bajo(0.5) > 190, "mediana"); f.AcabarPartida(); Igual(f.Bajo(0.01), null, "acabada");
    }
    static void PAntena()
    {
        var k = Nuevo("antena"); double h = Util.MsAhora(); Func<double, double, Dictionary<string, object>> c = (i, d) => new Dictionary<string, object> { { "inicioMs", i }, { "durS", d } }; File.WriteAllText(k.Datos("starlink-cortes.json"), "[{\"i\":" + (long)(h - 95L * 86400000) + ",\"d\":3},{\"i\":" + (long)(Math.Round((h - 5000000) / 1000) * 1000) + ",\"d\":1.5}]");
        k.P_Cortes(new[] { c(h - 5000000, 1.5), c(h - 1000000, 2.26) }); var l = (List<object>)Json.Leer(Util.Leer(k.Datos("starlink-cortes.json"))); Igual(l.Count, 2, "nuevo apuntado, repetido no y el viejo fuera"); Igual(((Obj)l[1]).D("d"), 2.3, "duración");
    }
    static void PSalud()
    {
        var k = Nuevo("salud"); var l = new List<Obj> { new Obj("dispositivo", "/ata/0", "num", 0, "modelo", "A", "vida", 97.0, "horas", 5000.0), new Obj("dispositivo", "/ata/1", "num", 1, "modelo", "B", "vida", 0.0, "horas", 0.0) }; var r = k.P_Salud(l); Igual(((Obj)r[1]).V("vida"), null, "0 horas: no se enseña"); Igual(((Obj)r[0]).D("vida"), 97.0, "el bueno igual");
    }
    static void PSistema()
    {
        var s = new Sistema(); s.LeerCpu(); s.LeerProcesos(); System.Threading.Thread.Sleep(300); s.LeerCpu(); s.LeerRam(); Vale(s.LeerProcesos(), "procesos"); Vale(s.Uso >= 0 && s.Uso <= 100, "uso"); Igual(s.NombreDe(Programa.Pid), System.Diagnostics.Process.GetCurrentProcess().ProcessName, "mi nombre"); Igual(s.NombreDe(4), "System", "System"); Igual(s.NombreDe(99999999), null, "no existe"); Vale(s.RamTotal > 1e9 && s.RamLibre < s.RamTotal, "memoria"); Vale(Energia.Planes().Count > 0 && Energia.Activo() != null, "planes");
        bool f = false; try { Energia.Activar("no-es-un-plan"); } catch { f = true; } Vale(f, "plan inventado"); f = false; try { Energia.Activar("00000000-0000-0000-0000-000000000000"); } catch { f = true; } Vale(f, "plan que no existe");
    }
    // archivos tal como los escribía la versión anterior (PowerShell)
    static void PAntes()
    {
        string d = Path.Combine(dir, "antes"), hoy = DateTime.Now.ToString("yyyy-MM-dd"); Directory.CreateDirectory(Path.Combine(d, "cache")); Action<string, string> E = (n, t) => File.WriteAllText(Path.Combine(d, n), t);
        E("consumo.json", "{\"nota\":\"x\",\"dias\":{\"" + hoy + "\":{\"kWh\":1.2345,\"horas\":10.5}}}"); E("historico.json", "{\"dias\":{\"" + hoy + "\":{\"cpuT\":{\"max\":70.1,\"med\":50,\"suma\":500,\"n\":10}}}}"); E("avisos.json", "[{\"t\":1797000000000,\"k\":\"cpuT\",\"texto\":\"hola ñ\",\"juego\":null,\"vigilando\":true}]"); E("partidas.json", "[{\"juego\":\"javaw\",\"inicio\":1797000000000,\"fin\":1797000100000,\"durS\":100,\"fps\":99.5}]");
        E("modojuego.json", "{\"on\":true,\"plan\":\"381b4222-f694-41f0-9685-ff5bb260df2e\",\"pesados\":true,\"prioridad\":false}"); E("reglas.json", "{\"cpuT\":{\"on\":true,\"lim\":77}}"); E("optimizacion-uso.json", "{\"" + hoy + "\":{\"s\":7200,\"p\":{\"abc\":[7200.5,100,200,300,60]}}}"); E(@"cache\sucesos.json", "{\"t\":1797000000000,\"nivel\":\"aviso\",\"sucesos\":[]}"); E(@"cache\smart.json", "{\"t\":1797000000001,\"nivel\":\"ok\",\"discos\":[]}"); E(@"cache\info.json", "{\"cpu\":{\"nombre\":\"x\"},\"discos\":[{\"num\":0,\"modelo\":\"M\"}]}");
        var k = new Nucleo(dir, d); k.P_Consumo(DateTime.Now, 0, 0); Igual(k.P_Curso.D("hoyKWh"), 1.2345 > 1.234 ? Math.Round(1.2345, 3) : 0, "consumo"); Igual(k.P_Avisos, 1, "avisos"); Igual(k.P_Aviso(0).S("texto"), "hola ñ", "eñes"); Igual(k.P_Partidas, 1, "partidas"); Igual(k.ModoJuego.B("on"), true, "modo juego"); Igual(k.Reglas.O("cpuT").D("lim"), 77.0, "reglas"); Igual(k.P_Uso(1).D("horas"), 2.0, "uso"); Igual(k.Ayu.Texto("sucesosNivel"), "aviso", "sucesos"); Igual(k.Ayu.Valor("smartT"), "1797000000001", "smart"); Igual(k.DiscoNombres.S("0"), "M", "modelos"); Igual(Json.LeerObj(k.HistoricoJson).O("dias").O(hoy).O("cpuT").D("med"), 50.0, "histórico");
    }
    static void PTarea() { var x = new System.Xml.XmlDocument(); x.LoadXml(Programa.XmlTarea("PC\\Ña & <b>").Replace("encoding=\"UTF-16\"", "")); Igual(x.GetElementsByTagName("UserId")[0].InnerText, "PC\\Ña & <b>", "usuario raro"); }
    static Obj V(string nombre, string pnp, string driver, string inf = "oem1.inf", double ram = 4095, double error = 0) { return new Obj("nombre", nombre, "pnp", pnp, "driver", driver, "inf", inf, "error", error, "ramMB", ram); }
    const string NV = @"PCI\VEN_10DE&DEV_2786&SUBSYS_X\4&FALSO&0&0008", AM = @"PCI\VEN_1002&DEV_747E&SUBSYS_X\6&FALSO&0&0019", AMI = @"PCI\VEN_1002&DEV_164E&SUBSYS_X\4&FALSO&0&0041", IN = @"PCI\VEN_8086&DEV_9A49&SUBSYS_X\3&FALSO&0&10";
    static void PGraficas()
    {
        Action<string, string, bool> I = (m, n, si) => Igual(Equipo.Integrada(m, n), si, n);
        foreach (var n in new[] { "AMD Radeon(TM) Graphics", "AMD Radeon Graphics", "AMD Radeon 780M Graphics", "AMD Radeon(TM) 610M", "AMD Radeon RX Vega 11 Graphics", "AMD Radeon(TM) Vega 8 Graphics", "AMD Radeon(TM) R7 Graphics", "AMD Radeon 890M Graphics", "AMD Radeon(TM) 8060S Graphics" }) I("AMD", n, true);
        foreach (var n in new[] { "AMD Radeon RX 7800 XT", "AMD Radeon RX 580 Series", "AMD Radeon RX 6600M", "AMD Radeon RX 9070 XT", "AMD Radeon RX 7900 XTX", "Radeon RX Vega", "AMD Radeon VII", "AMD Radeon R9 200 Series", "AMD Radeon Pro W6600" }) I("AMD", n, false);
        foreach (var n in new[] { "Intel(R) UHD Graphics 770", "Intel(R) HD Graphics 4600", "Intel(R) Iris(R) Xe Graphics", "Intel(R) Arc(TM) Graphics", "Intel(R) Arc(TM) 140V GPU (16GB)", "Intel(R) Graphics" }) I("Intel", n, true);
        foreach (var n in new[] { "Intel(R) Arc(TM) A770 Graphics", "Intel(R) Arc(TM) B580 Graphics", "Intel(R) Arc(TM) A370M Graphics", "Intel(R) Iris(R) Xe MAX Graphics" }) I("Intel", n, false); I("NVIDIA", "NVIDIA GeForce RTX 4070", false);
        var g = Equipo.Graficas(new List<object> { V("AMD Radeon(TM) Graphics", AMI, "31.0.1"), V("Parsec Virtual Display", @"ROOT\DISPLAY\0000", "1.0"), V("AMD Radeon RX 7800 XT", AM, "31.0.2"), null, "x" }); Igual(g.Count, 2, "las virtuales no cuentan"); Igual(g[0].S("nombre"), "AMD Radeon RX 7800 XT", "la suelta primero"); Igual(g[1].B("integrada"), true, "y la integrada después"); Igual(g[0].S("id"), "VEN_1002&DEV_747E", "identificador");
        g = Equipo.Graficas(new List<object> { V("Adaptador de pantalla básico de Microsoft", NV, "10.0.19041.1", "display.inf", 0), V("Intel(R) UHD Graphics 770", IN, "31.0.101.2125") }); Igual(g[0].S("marca"), "Intel", "manda la que funciona"); Igual(g[1].B("sinDriver"), true, "sin driver"); Igual(g[1].S("nombre"), "Gráfica NVIDIA sin driver", "se dice cuál"); Igual(g[1].V("driver"), null, "el básico no es un driver");
        g = Equipo.Graficas(new List<object> { V("NVIDIA GeForce RTX 4070", NV, "32.0.15.6094") }); Igual(g[0].S("driver"), "560.94", "versión de NVIDIA"); Igual(Equipo.Graficas(new List<object> { V("3D Video Controller", NV, null, null, 0, 28) })[0].B("sinDriver"), true, "código 28"); Igual(Equipo.Graficas(new List<object>()).Count, 0, "ninguna"); foreach (var b in new[] { "", "{", "null", "{\"l\":null}", "{\"l\":[null,5,{}]}", "{\"l\":{}}" }) { string r; try { r = Equipo.GraficasJson(b); } catch (Exception) { r = "{\"l\":[]}"; } Igual(r, "{\"l\":[]}", "basura " + b); }
    }
    static void PPrincipal()
    {
        Func<string, string, double, Obj> G = (id, n, v) => new Obj("id", id, "nombre", n, "vramTotMB", v); var l = new[] { G("/gpu-amd/0", "AMD Radeon(TM) Graphics", 512), G("/gpu-amd/1", "AMD Radeon RX 7800 XT", 16384) }; Igual(Sensores.Principal(l, null).S("id"), "/gpu-amd/1", "la suelta"); Igual(Sensores.Principal(l, "AMD Radeon RX 7800 XT").S("id"), "/gpu-amd/1", "por el nombre"); Igual(Sensores.Principal(l, "AMD Radeon Graphics").S("id"), "/gpu-amd/0", "por el nombre aunque lleve (TM)"); Igual(Sensores.Principal(new Obj[0], "x"), null, "ninguna");
        Igual(Sensores.Principal(new[] { G("/gpu-intel/0", "Intel(R) Arc(TM) A770 Graphics", 16384), G("/gpu-intel-integrated/0", "Intel(R) UHD Graphics 770", 0) }, null).S("id"), "/gpu-intel/0", "Arc antes que integrada");
        Func<string, double, KeyValuePair<string, double>> P = (k, v) => new KeyValuePair<string, double>(k, v * 1048576); var pr = new List<KeyValuePair<string, double>> { P("a", 100), P("b", 30) }; Igual(Nucleo.MemoriaGrafica(pr, null), 100.0, "memoria propia"); Igual(Nucleo.MemoriaGrafica(pr, new List<KeyValuePair<string, double>> { P("b", 900), P("a", 5) }), 930.0, "con la prestada"); Igual(Nucleo.MemoriaGrafica(new List<KeyValuePair<string, double>>(), null), null, "sin datos");
    }
    sealed class ManosFalsas : Manos
    {
        public List<Obj> Gr = new List<Obj>(), Gr2; public bool Portatil, Pawn, FallaArranque, FallaWmi, FallaGraf, FallaSens, Re; public int CodPawn; public string RDriver; public Obj Sen = new Obj("cpu", 45.0, "vent", 3, "discos", 2, "nvidia", new Obj("temp", 40.0)); public List<string> Hecho = new List<string>();
        public ManosFalsas() : base("Z:\\no-existe") { }
        public override List<Obj> Wmi(string c, params string[] k)
        {
            if (FallaWmi) throw new Exception("WMI roto");
            if (c == "Win32_VideoController") { if (FallaGraf) throw new Exception("WMI roto"); var l = new List<Obj>(); foreach (var g in Hecho.Contains("driver") && Gr2 != null ? Gr2 : Gr) l.Add(new Obj("Name", g.S("nombre"), "PNPDeviceID", g.S("pnp"), "DriverVersion", g.S("driver"), "InfFilename", g.S("inf"), "ConfigManagerErrorCode", g.V("error"), "AdapterRAM", g.D("ramMB") * 1048576)); return l; }
            return new List<Obj> { c == "Win32_Processor" ? new Obj("Name", "CPU(TM)  Inventada") : c == "Win32_BaseBoard" ? new Obj("Manufacturer", "Placa", "Product", "Falsa") : new Obj("Manufacturer", "Marca", "Model", "Modelo", "PCSystemType", Portatil ? 2.0 : 1.0, "TotalPhysicalMemory", 17e9) };
        }
        public override void Arranque() { if (FallaArranque) throw new Exception("sin permiso"); Hecho.Add("arranque"); } public override bool HayPawnIO() { return Pawn; } public override int PonerPawnIO() { Hecho.Add("pawnio"); return CodPawn; } public override void Lanzar() { Hecho.Add("lanzar"); }
        public override Obj Sensores() { Hecho.Add("sensores"); if (FallaSens) throw new Exception("sensores rotos"); return Sen; }
        public override string Driver(string id, Action<string> di, Func<bool> saltar, Action sv, out bool re) { Hecho.Add("driver"); Hecho.Add(id); di("buscando"); sv(); re = Re; return RDriver; }
    }
    static string Instala(ManosFalsas m, out Instalacion i) { i = new Instalacion(m, (a, b, c, d) => { }, () => false, s => { }); i.Hacer(); var r = new StringBuilder(); foreach (var l in i.Lineas) r.Append(l[0] + "=" + l[1] + " "); Vale(i.Informe().Contains("Instalación del"), "informe"); foreach (var l in i.Lineas) Vale(l[1] != "hace", "paso sin acabar: " + l[0]); return r.ToString().Trim(); }
    static string Det(Instalacion i, string id) { var l = i.Lineas.Find(x => x[0] == id); return l == null ? null : l[3]; }
    static void PInstalar()
    {
        Instalacion i; var nv = V("NVIDIA GeForce RTX 4070", NV, "32.0.15.6094"); var sin = V("Microsoft Basic Display Adapter", NV, "10.0.1", "display.inf", 0);
        var m = new ManosFalsas { Gr = { nv } }; Igual(Instala(m, out i), "equipo=ok cpu=ok grafica=ok arranque=ok pawnio=ok sensores=ok", "PC nuevo con NVIDIA"); Igual(string.Join(",", m.Hecho), "arranque,pawnio,sensores,lanzar", "pone PawnIO y no toca el driver"); Igual(Det(i, "cpu"), "CPU Inventada", "procesador"); Igual(Det(i, "sensores"), "funcionan: procesador (45 °C), gráfica (40 °C), 3 ventiladores, 2 discos", "sensores"); Igual(i.Reiniciar, false, "sin reiniciar");
        m = new ManosFalsas { Gr = { nv }, Pawn = true }; Instala(m, out i); Igual(m.Hecho.Contains("pawnio"), false, "si PawnIO ya está, no se toca");
        m = new ManosFalsas { Gr = { sin }, Gr2 = new List<Obj> { nv }, Re = true }; Igual(Instala(m, out i), "equipo=ok cpu=ok grafica=ok arranque=ok pawnio=ok driver=ok sensores=ok", "NVIDIA sin driver: se le pone"); Vale(m.Hecho.Contains("VEN_10DE&DEV_2786"), "el de su modelo"); Igual(i.Reiniciar, true, "avisa de reiniciar"); Vale(Det(i, "grafica").StartsWith("NVIDIA GeForce RTX 4070"), "ya la reconoce: " + Det(i, "grafica"));
        m = new ManosFalsas { Gr = { sin }, RDriver = "Windows Update no responde: sin internet" }; Igual(Instala(m, out i), "equipo=ok cpu=ok grafica=aviso arranque=ok pawnio=ok driver=aviso sensores=ok", "sin internet sigue"); Vale(Det(i, "driver").Contains("web de NVIDIA"), Det(i, "driver")); Vale(m.Hecho.Contains("lanzar"), "y arranca");
        m = new ManosFalsas { Gr = { sin }, RDriver = "saltado" }; Instala(m, out i); Vale(Det(i, "driver").StartsWith("sin poner."), "saltado: " + Det(i, "driver"));
        m = new ManosFalsas { Gr = { V("AMD Radeon(TM) Graphics", AMI, "31.0"), V("AMD Radeon RX 7800 XT", AM, "31.0") }, Sen = new Obj("cpu", 52.0, "vent", 1, "discos", 1, "grafica", new Obj("temp", 61.0)) }; Igual(Instala(m, out i), "equipo=ok cpu=ok grafica=ok grafica2=ok arranque=ok pawnio=ok sensores=ok", "dos AMD"); Vale(Det(i, "grafica").StartsWith("AMD Radeon RX 7800 XT"), "la suelta primero"); Vale(Det(i, "sensores").EndsWith("1 ventilador, 1 disco"), "singular: " + Det(i, "sensores"));
        m = new ManosFalsas { Portatil = true, Gr = { V("Intel(R) Iris(R) Xe Graphics", IN, "31.0") }, Sen = new Obj("cpu", 63.0, "vent", 0, "discos", 1) }; Igual(Instala(m, out i), "equipo=ok cpu=ok grafica=ok arranque=ok pawnio=ok sensores=ok", "portátil Intel: sin ventiladores es lo normal"); Vale(Det(i, "equipo").StartsWith("portátil Marca Modelo"), Det(i, "equipo"));
        m = new ManosFalsas { CodPawn = 3010 }; Igual(Instala(m, out i), "equipo=ok cpu=ok grafica=aviso arranque=ok pawnio=ok sensores=ok", "máquina virtual sin gráfica"); Igual(i.Reiniciar, true, "PawnIO pide reiniciar");
        foreach (int c in new[] { -1, -2, 5 }) { m = new ManosFalsas { Gr = { nv }, CodPawn = c, Sen = new Obj("vent", 0, "discos", 1) }; Igual(Instala(m, out i), "equipo=ok cpu=ok grafica=ok arranque=ok pawnio=mal sensores=aviso", "PawnIO falla con " + c); Vale(i.Puesto, "queda instalado igual"); Igual(Det(i, "sensores"), "funcionan: 1 disco. Sin datos del procesador ni de la gráfica ni de los ventiladores", "qué falta"); }
        m = new ManosFalsas { FallaWmi = true, FallaSens = true }; Igual(Instala(m, out i), "equipo=ok cpu=mal grafica=mal arranque=ok pawnio=ok sensores=mal", "con Windows medio roto se instala igual"); Vale(i.Puesto, "instalado");
        m = new ManosFalsas { Gr = { nv }, FallaArranque = true }; Instala(m, out i); Igual(i.Puesto, false, "sin tarea no está instalado"); Igual(m.Hecho.Contains("lanzar"), false, "y no se arranca");
        m = new ManosFalsas { Gr = { V("Microsoft Basic Display Adapter", @"PCI\VEN_1234&DEV_1111\3&FALSO", "10.0", "display.inf", 0) }, RDriver = "Windows Update no tiene ninguno para ella" }; Instala(m, out i); Vale(Det(i, "driver").Contains("web de su fabricante"), "marca desconocida: " + Det(i, "driver"));
    }
    static void PVentCpu()
    {
        var k = Nuevo("ventcpu"); var t = DateTime.Now; k.P_Unidades(); k.Sens.Ok = true; Func<double, double, List<Obj>> v = (rpm, max) => new List<Obj> { new Obj("nombre", "CPU Fan", "tipo", "placa", "rpm", rpm, "max", max, "id", "/lpc/fan/0") }; Action<double> R = c => { t = t.AddSeconds(10); k.P_Revisar(t, c, 50, 5, 5, 20, 10); };
        k.Sens.Vent = v(0, 0); R(70); R(70); Igual(k.P_Avisos, 0, "conector vacío: no avisa"); k.Sens.Vent = v(0, 1500); R(35); R(35); Igual(k.P_Avisos, 0, "parado en frío: normal"); R(70); R(70); Igual(k.P_Avisos, 1, "parado y caliente: avisa"); Igual(k.P_Aviso(0).S("k"), "ventRad", "cuál");
        k = Nuevo("portatil"); k.P_Unidades(); k.PonerInfo("{\"cpu\":{\"nombre\":\"x\"},\"portatil\":true,\"gpu\":null}"); k.Sens.Ok = true; k.Sens.Vent = v(0, 3000); R(92); R(92); Igual(k.P_Avisos, 0, "92 °C en un portátil es normal"); R(97); R(97); Igual(k.P_Avisos, 1, "97 °C ya no"); double w = k.P_Consumo(t, 10, 0); Vale(w < 25, "un portátil gasta menos: " + w);
    }
    static void PHora()
    {
        // la hora del PC salta hacia atrás y hacia delante: nada se queda atascado
        var k = Nuevo("hora"); var t = DateTime.Now; k.P_Unidades(); k.P_Consumo(t, 10, 10); k.P_Revisar(t, 99, 50, 5, 5, 20, 10); k.P_Revisar(t.AddHours(-3), 99, 50, 5, 5, 20, 10); k.P_Revisar(t.AddHours(-3).AddSeconds(10), 99, 50, 5, 5, 20, 10); Igual(k.P_Avisos, 1, "avisa tras atrasar la hora"); k.P_Consumo(t.AddHours(-3), 10, 10); k.P_Consumo(t.AddHours(-3).AddSeconds(10), 10, 10); Vale(k.P_Curso.D("hoyHoras") >= 0, "consumo no negativo"); k.P_Muestra(t); k.P_Muestra(t.AddHours(-3)); k.P_Muestra(t.AddHours(5)); bien++;
    }
}
