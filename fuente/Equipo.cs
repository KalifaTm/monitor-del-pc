// Qué piezas tiene este equipo. De cada gráfica interesa la marca, si va dentro del procesador, si le falta el driver y
// cuál es la principal: con eso la app sabe de dónde leerla (NVIDIA: NVML; AMD e Intel: LibreHardwareMonitorLib).
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Microsoft.Win32;

public static class Equipo
{
    public static string Marca(string pnp)
    {
        string p = (pnp ?? "").ToUpperInvariant(); if (!p.StartsWith("PCI\\")) return null;   // pantallas virtuales, USB, escritorio remoto
        return p.Contains("VEN_10DE") ? "NVIDIA" : p.Contains("VEN_1002") || p.Contains("VEN_1022") ? "AMD" : p.Contains("VEN_8086") ? "Intel" : "otra";
    }
    static readonly Regex ADORNOS = new Regex(@"\((TM|R|C)\)|™|®", RegexOptions.IgnoreCase), ESPACIOS = new Regex(@"\s+"),
        AMD_INT = new Regex(@"Graphics$|\b[6-9]\d0M\b|\b80[4-6]0S\b", RegexOptions.IgnoreCase), INTEL_SUELTA = new Regex(@"\bArc\b.*\b[AB]\d{2,3}M?\b|Iris Xe MAX|\bDG1\b", RegexOptions.IgnoreCase), ID = new Regex(@"VEN_[0-9A-F]{4}&DEV_[0-9A-F]{4}", RegexOptions.IgnoreCase);
    public static string Limpio(string n) { return ESPACIOS.Replace(ADORNOS.Replace(n ?? "", " "), " ").Trim(); }
    // la que va dentro del procesador: usa la memoria del PC y su consumo ya cuenta en el del procesador
    public static bool Integrada(string marca, string nombre)
    {
        string n = Limpio(nombre);
        return marca == "Intel" ? !INTEL_SUELTA.IsMatch(n) : marca == "AMD" && AMD_INT.IsMatch(n) && !n.Contains("Radeon Pro W");
    }
    // l: lo que cuenta Windows de cada una (nombre, pnp, driver, inf, error, ramMB). Sale ordenado: la primera es la principal.
    public static List<Obj> Graficas(List<object> l)
    {
        var r = new List<Obj>();
        foreach (var x in l)
        {
            var q = x as Obj; if (q == null) continue; string pnp = q.S("pnp"), m = Marca(pnp); if (m == null) continue;
            // «display.inf» es el driver básico de Windows: da imagen y nada más
            bool sin = string.Equals(q.S("inf"), "display.inf", StringComparison.OrdinalIgnoreCase) || q.D("error") == 28 || string.IsNullOrEmpty(q.S("driver")); string v = q.S("driver"), n = Limpio(q.S("nombre")), bonita; double? vram = q.N("ramMB");
            Registro(pnp, ref vram, out bonita); if (m == "NVIDIA") { var d = (v ?? "").Replace(".", ""); if (d.Length >= 5) bonita = d.Substring(d.Length - 5, 3) + "." + d.Substring(d.Length - 2); }
            var id = ID.Match(pnp);
            r.Add(new Obj("nombre", sin || n.Length == 0 ? "Gráfica " + (m == "otra" ? "" : m + " ") + "sin driver" : n, "marca", m, "integrada", !sin && Integrada(m, n), "sinDriver", sin, "driver", sin ? null : bonita ?? v, "vramMB", sin || vram < 1 ? null : vram, "id", id.Success ? id.Value.ToUpperInvariant() : null));
        }
        var orden = new Dictionary<Obj, int>(); for (int i = 0; i < r.Count; i++) orden[r[i]] = i;
        r.Sort((a, b) => { int c = a.B("sinDriver").CompareTo(b.B("sinDriver")); if (c == 0) c = a.B("integrada").CompareTo(b.B("integrada")); if (c == 0) c = b.D("vramMB").CompareTo(a.D("vramMB")); return c != 0 ? c : orden[a] - orden[b]; });
        return r;
    }
    public static string GraficasJson(string brutas) { return Json.Texto(new Obj("l", Graficas((Json.LeerObj(brutas) ?? new Obj()).L("l")))); }
    // Windows solo dice hasta 4 GB de memoria de vídeo; la cifra entera y la versión «de cara al público» están en el registro
    static void Registro(string pnp, ref double? vram, out string version)
    {
        version = null;
        try
        {
            string clase; using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + pnp)) clase = k == null ? null : k.GetValue("Driver") as string; if (clase == null) return;
            using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\" + clase))
            {
                if (k == null) return; version = k.GetValue("RadeonSoftwareVersion") as string; if (version == "") version = null;
                var t = k.GetValue("HardwareInformation.qwMemorySize"); if (t is long && (long)t > 0) vram = Math.Round((long)t / 1048576.0);
            }
        }
        catch { }
    }
}
