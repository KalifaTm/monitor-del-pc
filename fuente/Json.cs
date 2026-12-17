// JSON mínimo: lo justo para escribir y leer los datos del monitor sin cargar bibliotecas grandes.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

// Objeto con claves en orden de inserción (Dictionary lo conserva mientras no se borre nada)
public class Obj : Dictionary<string, object>
{
    public Obj() { }
    public Obj(params object[] pares) { for (int i = 0; i + 1 < pares.Length; i += 2) this[(string)pares[i]] = pares[i + 1]; }
    public object V(string k) { object v; return TryGetValue(k, out v) ? v : null; }
    public string S(string k) { var v = V(k); return v == null ? null : v as string ?? Json.Texto(v); }
    public double? N(string k) { return Json.Num(V(k)); }
    public double D(string k) { return N(k) ?? 0; }
    public bool B(string k) { var v = V(k); if (v is bool) return (bool)v; var s = v as string; if (s != null) return s.Length > 0; var n = Json.Num(v); return n != null ? n != 0 : v != null; }
    public Obj O(string k) { return V(k) as Obj; }
    public List<object> L(string k) { var v = V(k); var l = v as List<object>; if (l != null) return l; l = new List<object>(); if (v != null) l.Add(v); return l; }
}
// JSON ya escrito que se mete tal cual dentro de otro
public sealed class Crudo { public readonly string T; public Crudo(string t) { T = string.IsNullOrEmpty(t) ? "null" : t; } }

public static class Json
{
    static readonly CultureInfo INV = CultureInfo.InvariantCulture;
    public static double? Num(object v)
    {
        if (v == null) return null;
        if (v is double) { var d = (double)v; return double.IsNaN(d) || double.IsInfinity(d) ? (double?)null : d; }
        if (v is int) return (int)v; if (v is long) return (long)v; if (v is float) return (float)v;
        if (v is bool) return (bool)v ? 1 : 0;
        var s = v as string; double r;
        return s != null && double.TryParse(s, NumberStyles.Float, INV, out r) ? r : (double?)null;
    }
    public static string Texto(object o) { var b = new StringBuilder(256); Escribir(b, o); return b.ToString(); }
    // lo que publica un módulo: texto que ya es JSON, o un objeto de PowerShell sin convertir
    public static string YaHecho(object o) { o = Desnudo(o); return o as string ?? Texto(o); }
    public static bool Vale(string t) { try { Leer(t); return !string.IsNullOrEmpty(t); } catch { return false; } }
    // PowerShell envuelve a veces los valores en PSObject: se saca lo de dentro (sin depender de su biblioteca)
    static object Desnudo(object o) { while (o != null && o.GetType().FullName == "System.Management.Automation.PSObject") o = o.GetType().GetProperty("BaseObject").GetValue(o, null); return o; }
    public static void Escribir(StringBuilder b, object o)
    {
        o = Desnudo(o);
        if (o == null) { b.Append("null"); return; }
        var s = o as string; if (s != null) { Cadena(b, s); return; }
        if (o is bool) { b.Append((bool)o ? "true" : "false"); return; }
        if (o is int) { b.Append(((int)o).ToString(INV)); return; }
        if (o is long) { b.Append(((long)o).ToString(INV)); return; }
        if (o is double) { Numero(b, (double)o); return; }
        if (o is float) { Numero(b, Math.Round((float)o, 4)); return; }
        var c = o as Crudo; if (c != null) { b.Append(c.T); return; }
        var dic = o as IDictionary;
        if (dic != null)
        {
            b.Append('{'); bool p = true; var e = dic.GetEnumerator();
            while (e.MoveNext()) { if (!p) b.Append(','); p = false; Cadena(b, Convert.ToString(e.Key, INV)); b.Append(':'); Escribir(b, e.Value); }
            b.Append('}'); return;
        }
        var l = o as IEnumerable;
        if (l != null) { b.Append('['); bool p = true; foreach (var x in l) { if (!p) b.Append(','); p = false; Escribir(b, x); } b.Append(']'); return; }
        if (o is decimal || o is uint || o is ulong || o is short || o is ushort || o is byte || o is sbyte) { Numero(b, Convert.ToDouble(o, INV)); return; }
        Cadena(b, Convert.ToString(o, INV));
    }
    static void Numero(StringBuilder b, double d)
    {
        if (double.IsNaN(d) || double.IsInfinity(d)) b.Append("null");
        else if (d == Math.Floor(d) && Math.Abs(d) < 1e15) b.Append(((long)d).ToString(INV));
        else b.Append(d.ToString("R", INV));
    }
    static void Cadena(StringBuilder b, string s)
    {
        b.Append('"');
        foreach (char c in s)
        {
            switch (c)
            {
                case '"': b.Append("\\\""); break;
                case '\\': b.Append("\\\\"); break;
                case '\n': b.Append("\\n"); break;
                case '\r': b.Append("\\r"); break;
                case '\t': b.Append("\\t"); break;
                default: if (c < 32 || c == 0x2028 || c == 0x2029 || (c >= 0xD800 && c <= 0xDFFF && false)) b.Append("\\u").Append(((int)c).ToString("x4")); else b.Append(c); break;
            }
        }
        b.Append('"');
    }

    // ---- lectura: objetos = Obj, listas = List<object>, números = double ----
    public static object Leer(string t)
    {
        if (t == null) return null;
        int i = 0; if (t.Length > 0 && t[0] == '\uFEFF') i = 1;
        var v = Valor(t, ref i, 0); Blancos(t, ref i);
        if (i < t.Length) throw new FormatException("JSON con texto de más en la posición " + i);
        return v;
    }
    public static Obj LeerObj(string t) { try { return Leer(t) as Obj; } catch { return null; } }
    static void Blancos(string t, ref int i) { while (i < t.Length && (t[i] == ' ' || t[i] == '\n' || t[i] == '\r' || t[i] == '\t')) i++; }
    static Exception Mal(int i) { return new FormatException("JSON no válido en la posición " + i); }
    static object Valor(string t, ref int i, int nivel)
    {
        if (nivel > 60) throw Mal(i);
        Blancos(t, ref i); if (i >= t.Length) throw Mal(i);
        char c = t[i];
        if (c == '{')
        {
            var o = new Obj(); i++; Blancos(t, ref i);
            if (i < t.Length && t[i] == '}') { i++; return o; }
            while (true)
            {
                Blancos(t, ref i); if (i >= t.Length || t[i] != '"') throw Mal(i);
                var k = Cad(t, ref i); Blancos(t, ref i);
                if (i >= t.Length || t[i] != ':') throw Mal(i); i++;
                o[k] = Valor(t, ref i, nivel + 1); Blancos(t, ref i);
                if (i >= t.Length) throw Mal(i);
                if (t[i] == ',') { i++; continue; }
                if (t[i] == '}') { i++; return o; }
                throw Mal(i);
            }
        }
        if (c == '[')
        {
            var l = new List<object>(); i++; Blancos(t, ref i);
            if (i < t.Length && t[i] == ']') { i++; return l; }
            while (true)
            {
                l.Add(Valor(t, ref i, nivel + 1)); Blancos(t, ref i);
                if (i >= t.Length) throw Mal(i);
                if (t[i] == ',') { i++; continue; }
                if (t[i] == ']') { i++; return l; }
                throw Mal(i);
            }
        }
        if (c == '"') return Cad(t, ref i);
        if (Es(t, i, "true")) { i += 4; return true; }
        if (Es(t, i, "false")) { i += 5; return false; }
        if (Es(t, i, "null")) { i += 4; return null; }
        int j = i; while (j < t.Length && (char.IsDigit(t[j]) || t[j] == '-' || t[j] == '+' || t[j] == '.' || t[j] == 'e' || t[j] == 'E')) j++;
        double d; if (j == i || !double.TryParse(t.Substring(i, j - i), NumberStyles.Float, INV, out d)) throw Mal(i);
        i = j; return d;
    }
    static bool Es(string t, int i, string p) { return string.CompareOrdinal(t, i, p, 0, p.Length) == 0; }
    static string Cad(string t, ref int i)
    {
        int j = ++i; while (j < t.Length && t[j] != '"' && t[j] != '\\') j++;
        if (j < t.Length && t[j] == '"') { var r = t.Substring(i, j - i); i = j + 1; return r; }
        var b = new StringBuilder();
        while (true)
        {
            if (i >= t.Length) throw Mal(i);
            char c = t[i++];
            if (c == '"') return b.ToString();
            if (c != '\\') { b.Append(c); continue; }
            if (i >= t.Length) throw Mal(i);
            c = t[i++];
            switch (c)
            {
                case 'n': b.Append('\n'); break; case 'r': b.Append('\r'); break; case 't': b.Append('\t'); break;
                case 'b': b.Append('\b'); break; case 'f': b.Append('\f'); break;
                case 'u':
                    int v; if (i + 4 > t.Length || !int.TryParse(t.Substring(i, 4), NumberStyles.HexNumber, INV, out v)) throw Mal(i);
                    b.Append((char)v); i += 4; break;
                default: b.Append(c); break;
            }
        }
    }
}
