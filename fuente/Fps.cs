// FPS: PresentMon (Intel) solo está en marcha mientras algo usa la gráfica de verdad. Cada fotograma queda
// apuntado por programa durante 10 s.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;

public struct Marco { public float Ms; public long T; }
public sealed class Candidato { public string Nombre; public double Fps, Ms, Bajo1; }

public sealed class Fps
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string n);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr j, int c, byte[] i, int n);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr j, IntPtr p);
    static IntPtr trabajo;
    // si el monitor muere de golpe, Windows cierra también PresentMon
    static void Atar(Process p)
    {
        try
        {
            if (trabajo == IntPtr.Zero) { trabajo = CreateJobObject(IntPtr.Zero, null); var b = new byte[144]; BitConverter.GetBytes(0x2000).CopyTo(b, 16); SetInformationJobObject(trabajo, 9, b, 144); }
            AssignProcessToJobObject(trabajo, p.Handle);
        }
        catch { }
    }

    public volatile string Estado = "reposo", Error = "";
    readonly string exe; volatile Process p; Thread hilo; volatile bool quiere; DateTime espera = DateTime.MinValue;
    readonly Dictionary<string, List<Marco>> apps = new Dictionary<string, List<Marco>>(StringComparer.OrdinalIgnoreCase);
    public string Juego; public long JMarcos; public double JSumaMs; public int[] Histo;   // partida en curso
    public Fps(string exe) { this.exe = exe; }
    public bool EnMarcha { get { return quiere; } }

    public void Encender()
    {
        if (quiere || DateTime.UtcNow < espera) return;
        if (!System.IO.File.Exists(exe)) { Estado = "sin-presentmon"; return; }
        quiere = true; hilo = new Thread(Leer, 256 * 1024) { IsBackground = true, Name = "fps" }; hilo.Start();
    }
    public void Apagar()
    {
        if (!quiere) return; quiere = false;
        var x = p; try { if (x != null && !x.HasExited) x.Kill(); } catch { }
        if (hilo != null) hilo.Join(3000);
        lock (apps) apps.Clear();
        if (Estado == "ok") Estado = "reposo";
    }
    void Leer()
    {
        Process y = null;
        try
        {
            var psi = new ProcessStartInfo(exe, "--output_stdout --no_console_stats --stop_existing_session --session_name monitorpc --exclude dwm.exe --no_track_input --no_track_display") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            string err = "";
            y = new Process { StartInfo = psi };
            y.ErrorDataReceived += (s, e) => { if (e.Data != null && err.Length < 2000) err += e.Data + "\n"; };
            y.Start(); Atar(y); p = y; y.BeginErrorReadLine();
            string cab = y.StandardOutput.ReadLine();
            if (cab == null || !cab.Contains("Application"))
            {
                y.WaitForExit(2000); if (!quiere) return;
                string m = err.ToLowerInvariant(); Estado = m.Contains("access denied") || m.Contains("elevated") || m.Contains("performance log") ? "sin-permiso" : "error";
                foreach (var l in err.Split('\n')) if (l.ToLowerInvariant().Contains("error")) { Error = l.Trim(); break; }
                espera = DateTime.UtcNow.AddSeconds(60); return;
            }
            var cols = cab.Split(','); int iApp = Array.IndexOf(cols, "Application"), iFt = -1;
            foreach (var n in new[] { "FrameTime", "MsBetweenPresents", "msBetweenPresents", "MsBetweenAppStart" }) if (iFt < 0) iFt = Array.IndexOf(cols, n);
            if (iFt < 0) { Estado = "error"; Error = "columnas desconocidas: " + cab; espera = DateTime.UtcNow.AddSeconds(60); return; }
            Estado = "ok"; Error = ""; string ln;
            while (quiere && (ln = y.StandardOutput.ReadLine()) != null) Linea(ln, iApp, iFt);
            if (quiere) { Estado = "error"; espera = DateTime.UtcNow.AddSeconds(10); }
        }
        catch (Exception e) { if (quiere) { Estado = "error"; Error = e.Message; espera = DateTime.UtcNow.AddSeconds(60); } }
        finally { try { if (y != null && !y.HasExited) y.Kill(); } catch { } p = null; if (y != null) y.Dispose(); quiere = false; }
    }
    static string Campo(string l, int n)
    {
        int i = 0; while (n-- > 0) { i = l.IndexOf(',', i) + 1; if (i == 0) return null; }
        int j = l.IndexOf(',', i); return j < 0 ? l.Substring(i) : l.Substring(i, j - i);
    }
    public void Linea(string l, int iApp, int iFt)
    {
        string a = Campo(l, iApp), f = Campo(l, iFt); double ms;
        if (a == null || f == null || !double.TryParse(f, NumberStyles.Float, CultureInfo.InvariantCulture, out ms) || ms <= 0 || ms > 2000) return;
        if (a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) a = a.Substring(0, a.Length - 4);
        lock (apps)
        {
            List<Marco> m; if (!apps.TryGetValue(a, out m)) { if (apps.Count > 200) return; apps[a] = m = new List<Marco>(256); }
            if (m.Count < 20000) m.Add(new Marco { Ms = (float)ms, T = DateTime.UtcNow.Ticks });
            if (Juego != null && string.Equals(a, Juego, StringComparison.OrdinalIgnoreCase)) { JMarcos++; JSumaMs += ms; Histo[Math.Min(Histo.Length - 1, (int)(ms * 10))]++; }
        }
    }
    public List<Candidato> Candidatos()
    {
        var r = new List<Candidato>(); long ah = DateTime.UtcNow.Ticks, l10 = ah - 100000000L, l1 = ah - 15000000L;
        lock (apps)
        {
            List<string> fuera = null;
            foreach (var kv in apps)
            {
                var m = kv.Value; int q = 0; while (q < m.Count && m[q].T < l10) q++;
                if (q > 0) m.RemoveRange(0, q);
                if (m.Count == 0) { if (fuera == null) fuera = new List<string>(); fuera.Add(kv.Key); continue; }
                int n = 0; double s = 0; for (int i = m.Count - 1; i >= 0 && m[i].T >= l1; i--) { n++; s += m[i].Ms; }
                if (n < 3) continue;
                var o = new float[m.Count]; for (int i = 0; i < o.Length; i++) o[i] = m[i].Ms;
                Array.Sort(o); double med = s / n;
                r.Add(new Candidato { Nombre = kv.Key, Fps = 1000 / med, Ms = med, Bajo1 = 1000 / o[Math.Min(o.Length - 1, (int)Math.Floor(o.Length * 0.99))] });
            }
            if (fuera != null) foreach (var k in fuera) apps.Remove(k);
        }
        return r;
    }
    public void EmpezarPartida(string j) { lock (apps) { JMarcos = 0; JSumaMs = 0; Histo = new int[2000]; Juego = j; } }
    public void AcabarPartida() { lock (apps) { Juego = null; Histo = null; } }
    // FPS del fotograma más lento de esa fracción de fotogramas (1 % low): histograma de 0,1 ms
    public double? Bajo(double frac)
    {
        lock (apps)
        {
            if (Histo == null) return null;
            double obj = Math.Max(1, JMarcos * frac); long ac = 0;
            for (int i = Histo.Length - 1; i >= 0; i--) { ac += Histo[i]; if (ac >= obj) return Math.Round(10000 / (i + 0.5), 1); }
            return null;
        }
    }
}
