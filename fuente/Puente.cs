// Lado del ayudante: lee las órdenes del monitor por la entrada estándar y le manda lo que publican los módulos en $estado.
// Cada línea de salida: \x01 clave \t JSON. El resto de lo que escriba PowerShell se ignora.
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

public sealed class Puente
{
    static readonly string[] TEXTO = { "espJson", "espGrandes", "espDup", "espVacias", "espRegistro", "discosJson", "limpiezaJson", "actJson", "segJson", "segResumen", "sucesosJson", "smartJson", "smartctl", "optJson", "optResumen", "conexJson", "conexResumen", "info" };   // ya son JSON (o un objeto pequeño, que se convierte al mandarlo)
    static readonly string[] VALOR = { "actPendientes", "actT", "actOcupado", "sucesosNivel", "sucesosT", "sucesosResumen", "smartNivel", "smartT" };
    static readonly string[] COLAS = { "espPedidos", "discosPedidos", "limpiezaPedidos", "conexPedidos", "segPedidos", "optPedidos" };
    readonly Hashtable e; readonly ConcurrentQueue<Obj> ordenes = new ConcurrentQueue<Obj>(); readonly AutoResetEvent hay = new AutoResetEvent(false);
    readonly Dictionary<string, object> ant = new Dictionary<string, object>(); readonly Stream sal; bool ocupadoAnt; public volatile bool Fin;
    public Puente(Hashtable estado)
    {
        e = estado; sal = Console.OpenStandardOutput(); foreach (var k in TEXTO) ant[k] = e[k]; foreach (var k in VALOR) ant[k] = e[k];
        var t = new Thread(Leer, 256 * 1024) { IsBackground = true }; t.Start();
    }
    void Leer()
    {
        try
        {
            using (var r = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)))
            {
                string l; while ((l = r.ReadLine()) != null) { Obj o = null; try { o = Json.LeerObj(l); } catch { } if (o == null) continue; if (o.S("m") == "fin") break; ordenes.Enqueue(o); hay.Set(); }
            }
        }
        catch { }
        Fin = true; e["seguir"] = false; hay.Set();   // el monitor se ha cerrado (o lo ha pedido): terminar con orden
    }
    void Escribir(string k, string v)
    {
        if (v.IndexOf('\n') >= 0 || v.IndexOf('\r') >= 0) v = v.Replace("\r", " ").Replace("\n", " ");
        var b = new UTF8Encoding(false).GetBytes("\u0001" + k + "\t" + v + "\n"); try { sal.Write(b, 0, b.Length); sal.Flush(); } catch { Fin = true; e["seguir"] = false; }
    }
    public void Responder(int id, int codigo, string cuerpo) { Escribir("resp", id + "\t" + codigo + "\t" + (cuerpo ?? "{}")); }
    public void Error(string modulo, string texto) { Escribir("error", modulo + ": " + texto); }
    public void Listo(string modulo) { Escribir("listo", modulo); }
    bool Tiene(string k, string t) { var s = e[k] as string; return s != null && s.IndexOf(t, StringComparison.Ordinal) >= 0; }
    public void Publicar()
    {
        foreach (var k in TEXTO) { var v = e[k]; if (ReferenceEquals(v, ant[k])) continue; ant[k] = v; Escribir(k, Json.YaHecho(v)); }
        foreach (var k in VALOR) { var v = e[k]; if (Equals(v, ant[k])) continue; ant[k] = v; Escribir(k, Json.Texto(v)); }
        var q = e["avisosExternos"] as ConcurrentQueue<object>; object x;
        while (q != null && q.TryDequeue(out x)) { var d = x as IDictionary; if (d != null) Escribir("aviso", Json.Texto(new Obj("k", "" + d["k"], "texto", "" + d["texto"]))); }
        bool oc = Tiene("espJson", "\"ocupado\":\"") || Tiene("limpiezaJson", "\"ocupado\":\"") || Tiene("discosJson", "\"ocupado\":{") || Tiene("segJson", "\"analisis\":{") || Tiene("segJson", "\"vigilancia\":{") || Tiene("conexJson", "\"terminada\":false") || Tiene("conexJson", "\"dnsCorriendo\":true");
        var ex = e["espObj"] as Explorador; if (ex != null && (!ex.Terminado || ex.DupOcupado)) oc = true;
        foreach (var k in COLAS) { var c = e[k] as ConcurrentQueue<object>; if (c != null && c.Count > 0) oc = true; }
        if (oc != ocupadoAnt) { ocupadoAnt = oc; Escribir("ocupado", oc ? "true" : "false"); }
    }
    // siguiente orden del monitor; mientras espera va mandando lo que cambia
    public Obj Siguiente(int ms) { Publicar(); Obj o; if (ordenes.TryDequeue(out o)) return o; hay.WaitOne(ms); return ordenes.TryDequeue(out o) ? o : null; }
}
