// La instalación: mira qué piezas tiene el equipo, pone lo que le falte a ESE equipo (el controlador de sensores y, si la
// gráfica no tiene driver, el de Windows Update), comprueba que los sensores responden y lo enseña antes de abrir la app.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Management;
using System.Text;
using System.Threading;
using System.Windows.Forms;

// Lo que toca Windows. En las pruebas se cambia por unas manos de mentira.
public class Manos
{
    public readonly string Raiz; public Manos(string raiz) { Raiz = raiz; }
    public virtual List<Obj> Wmi(string clase, params string[] campos)
    {
        var l = new List<Obj>(); var op = new EnumerationOptions { Timeout = TimeSpan.FromSeconds(30) };
        using (var b = new ManagementObjectSearcher(new ManagementScope(@"root\cimv2"), new ObjectQuery("SELECT " + string.Join(",", campos) + " FROM " + clase), op)) using (var r = b.Get())
            foreach (ManagementObject m in r) using (m) { var o = new Obj(); foreach (var c in campos) { var v = m[c]; o[c] = v == null || v is string || v is bool ? v : v is Array ? null : (object)Convert.ToDouble(v); } l.Add(o); }
        return l;
    }
    public virtual void Arranque() { }
    public virtual bool HayPawnIO() { return true; }
    public virtual int PonerPawnIO() { return 0; }      // código de salida; 3010 = hace falta reiniciar; -2 = no está el instalador
    public virtual void Lanzar() { }
    public virtual Obj Sensores()
    {
        var o = new Obj(); var n = new Nvml(); try { o["nvidia"] = n.Leer(false); } finally { n.Cerrar(); }
        var s = new Sensores(); string d = Path.Combine(Raiz, @"herramientas\lhm"); if (!s.Abrir(d)) { o["error"] = s.Error; return o; }
        try { s.Leer(true); Thread.Sleep(1200); s.Leer(true); o["cpu"] = s.Max(t => t.S("tipo") == "cpu"); o["temps"] = s.Temps.Count; int v = 0; foreach (var x in s.Vent) if (x.D("rpm") > 0) v++; o["vent"] = v; o["discos"] = s.Salud.Count; o["grafica"] = s.Gpu; if (!s.Ok) o["error"] = s.Error; } finally { s.Cerrar(); }
        return o;
    }
    // Windows Update: solo el driver de la gráfica que no lo tiene. Nunca cambia uno que ya funcione.
    public virtual string Driver(string id, Action<string> di, Func<bool> saltar, Action sinVuelta, out bool reiniciar)
    {
        bool re = false; string fallo = null; bool buscado = false; dynamic sesion = null, mejor = null;
        di("buscándolo en Windows Update (puede tardar unos minutos)…");
        var h = new Thread(() =>
        {
            try
            {
                sesion = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session", true)); dynamic r = sesion.CreateUpdateSearcher().Search("IsInstalled=0 and Type='Driver'"); DateTime f = DateTime.MinValue;
                foreach (dynamic u in r.Updates) { string hw = "" + u.DriverHardwareID; DateTime q = u.DriverVerDate; if (hw.IndexOf(id, StringComparison.OrdinalIgnoreCase) >= 0 && (bool)u.EulaAccepted && q > f) { f = q; mejor = u; } }
            }
            catch (Exception e) { fallo = e.Message; }
            buscado = true;
        }) { IsBackground = true }; h.Start();
        var c = System.Diagnostics.Stopwatch.StartNew(); while (!buscado && !saltar() && c.Elapsed.TotalMinutes < 15) Thread.Sleep(200);
        reiniciar = false; if (!buscado) return "saltado"; if (fallo != null) return "Windows Update no responde: " + fallo.Trim(); if (mejor == null) return "Windows Update no tiene ninguno para ella";
        sinVuelta(); di("descargando: " + mejor.Title);   // a partir de aquí no se deja a medias
        h = new Thread(() =>
        {
            try
            {
                dynamic l = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl", true)); l.Add(mejor); dynamic b = sesion.CreateUpdateDownloader(); b.Updates = l; if ((int)b.Download().ResultCode != 2) { fallo = "no se ha podido descargar"; return; }
                di("instalando: " + mejor.Title); dynamic i = sesion.CreateUpdateInstaller(); i.Updates = l; dynamic r = i.Install(); re = r.RebootRequired; if ((int)r.ResultCode != 2) fallo = "Windows no ha podido instalarlo";
            }
            catch (Exception e) { fallo = e.Message.Trim(); }
        }) { IsBackground = true }; h.Start(); h.Join(); reiniciar = re; return fallo;
    }
}

public sealed class Instalacion
{
    readonly Manos M; readonly Action<string, string, string, string> pinta; readonly Func<bool> saltar; readonly Action<bool> dejaSaltar;
    public readonly List<string[]> Lineas = new List<string[]>(); public bool Reiniciar, Puesto; public List<Obj> Graficas = new List<Obj>(); public bool Portatil;
    // pinta(id, estado, título, detalle): estado = hace, ok, aviso o mal
    public Instalacion(Manos m, Action<string, string, string, string> p, Func<bool> s, Action<bool> d) { M = m; pinta = p; saltar = s; dejaSaltar = d; }
    void Di(string id, string estado, string titulo, string detalle) { lock (Lineas) { int i = Lineas.FindIndex(x => x[0] == id); var l = new[] { id, estado, titulo, detalle ?? "" }; if (i < 0) Lineas.Add(l); else Lineas[i] = l; } pinta(id, estado, titulo, detalle ?? ""); }
    void Paso(string id, string titulo, Action f) { Di(id, "hace", titulo, "…"); try { f(); } catch (Exception e) { while (e.InnerException != null) e = e.InnerException; Di(id, "mal", titulo, e.Message.Trim()); } }
    List<Obj> Wmi(string clase, params string[] c) { try { return M.Wmi(clase, c); } catch { return new List<Obj>(); } }

    void LeerGraficas()
    {
        var l = new List<object>(); foreach (var g in M.Wmi("Win32_VideoController", "Name", "PNPDeviceID", "DriverVersion", "InfFilename", "ConfigManagerErrorCode", "AdapterRAM")) l.Add(new Obj("nombre", g.S("Name"), "pnp", g.S("PNPDeviceID"), "driver", g.S("DriverVersion"), "inf", g.S("InfFilename"), "error", g.V("ConfigManagerErrorCode"), "ramMB", g.N("AdapterRAM") > 0 ? (object)Math.Round(g.D("AdapterRAM") / 1048576) : null));
        Graficas = Equipo.Graficas(l);
    }
    static string Detalle(Obj g) { return g.S("nombre") + (g.B("integrada") ? " (integrada)" : g.N("vramMB") != null ? " · " + Math.Round(g.D("vramMB") / 1024) + " GB" : "") + (g.S("driver") == null ? "" : " · driver " + g.S("driver")); }
    void PintarGraficas()
    {
        if (Graficas.Count == 0) Di("grafica", "aviso", "Gráfica", "Windows no enseña ninguna: el resto funciona igual");
        for (int i = 0; i < Graficas.Count; i++) Di("grafica" + (i == 0 ? "" : "" + (i + 1)), Graficas[i].B("sinDriver") ? "aviso" : "ok", "Gráfica" + (Graficas.Count > 1 ? " " + (i + 1) : ""), Detalle(Graficas[i]));
    }

    public void Hacer()
    {
        // 1. qué hay en este equipo
        Paso("equipo", "Equipo", () =>
        {
            var s = Wmi("Win32_ComputerSystem", "Manufacturer", "Model", "PCSystemType", "TotalPhysicalMemory"); var b = Wmi("Win32_BaseBoard", "Manufacturer", "Product"); Portatil = s.Count > 0 && s[0].D("PCSystemType") == 2;
            string placa = b.Count > 0 ? (b[0].S("Manufacturer") + " " + b[0].S("Product")).Trim() : "", modelo = s.Count > 0 ? (s[0].S("Manufacturer") + " " + s[0].S("Model")).Trim() : ""; double ram = s.Count > 0 ? Math.Round(s[0].D("TotalPhysicalMemory") / 1073741824) : 0;
            string q = Portatil ? "portátil " + modelo : "sobremesa" + (placa.Length > 0 ? " con placa " + placa : ""); Di("equipo", "ok", "Equipo", q + (ram > 0 ? " · " + ram + " GB de memoria" : ""));
        });
        Paso("cpu", "Procesador", () => { var p = M.Wmi("Win32_Processor", "Name"); Di("cpu", "ok", "Procesador", p.Count > 0 ? Equipo.Limpio(p[0].S("Name")) : "sin identificar"); });
        Paso("grafica", "Gráfica", () => { LeerGraficas(); PintarGraficas(); });

        // 2. lo que hace falta siempre
        Paso("arranque", "Arranque con Windows", () => { M.Arranque(); Puesto = true; Di("arranque", "ok", "Arranque con Windows", "puesto, con un icono en el escritorio"); });
        Paso("pawnio", "Controlador de sensores", () =>
        {
            if (M.HayPawnIO()) { Di("pawnio", "ok", "Controlador de sensores", "ya estaba instalado"); return; }
            Di("pawnio", "hace", "Controlador de sensores", "instalando PawnIO…"); int r = M.PonerPawnIO(); if (r == 3010) Reiniciar = true;
            if (r == 0 || r == 3010) Di("pawnio", "ok", "Controlador de sensores", "PawnIO instalado" + (r == 3010 ? "; se activa al reiniciar" : "")); else Di("pawnio", "mal", "Controlador de sensores", r == -2 ? "falta herramientas\\PawnIO_setup.exe: descomprime otra vez el zip entero" : "no se ha podido instalar PawnIO (código " + r + "): faltarán el procesador y los ventiladores");
        });

        // 3. lo que le falte a la gráfica de este equipo
        var sin = Graficas.FindAll(g => g.B("sinDriver") && g.S("id") != null);
        if (sin.Count > 0) Paso("driver", "Driver de la gráfica", () =>
        {
            string mal = null; int puestos = 0; foreach (var g in sin)
            {
                bool re; dejaSaltar(true); string r; try { r = M.Driver(g.S("id"), t => Di("driver", "hace", "Driver de la gráfica", t), saltar, () => dejaSaltar(false), out re); } finally { dejaSaltar(false); }
                if (re) Reiniciar = true; if (r == null) puestos++; else mal = r == "saltado" ? "sin poner. " + Manual(g) : r + ". " + Manual(g);
            }
            if (puestos > 0) { Thread.Sleep(0); try { LeerGraficas(); PintarGraficas(); } catch { } }
            if (mal == null) Di("driver", "ok", "Driver de la gráfica", "instalado" + (Reiniciar ? "; se activa al reiniciar" : "")); else Di("driver", "aviso", "Driver de la gráfica", mal);
        });

        // 4. comprobar que los sensores responden de verdad en este equipo
        Paso("sensores", "Sensores", () =>
        {
            Di("sensores", "hace", "Sensores", "comprobando…"); Obj o = null; Exception ex = null; var h = new Thread(() => { try { o = M.Sensores(); } catch (Exception e) { ex = e; } }) { IsBackground = true }; h.Start();
            if (!h.Join(60000)) { Di("sensores", "aviso", "Sensores", "tardan demasiado en contestar; el monitor lo volverá a intentar"); return; } if (ex != null) throw ex;
            var si = new List<string>(); var no = new List<string>(); Action<bool, string, string> A = (hay, a, b) => { if (hay) si.Add(a); else if (b != null) no.Add(b); };
            A(o.N("cpu") != null, "procesador (" + Math.Round(o.D("cpu")) + " °C)", "del procesador"); var gr = o.O("nvidia") ?? o.O("grafica"); var pr = Graficas.Count > 0 ? Graficas[0] : null;
            A(gr != null && (gr.N("temp") != null || gr.N("uso") != null), "gráfica" + (gr != null && gr.N("temp") != null ? " (" + Math.Round(gr.D("temp")) + " °C)" : ""), pr == null || pr.B("sinDriver") || pr.B("integrada") ? null : "de la gráfica");
            double v = o.D("vent"), d = o.D("discos"); A(v > 0, v + (v == 1 ? " ventilador" : " ventiladores"), Portatil ? null : "de los ventiladores"); A(d > 0, d + (d == 1 ? " disco" : " discos"), "de los discos");
            string t = (si.Count > 0 ? "funcionan: " + string.Join(", ", si) : "") + (no.Count > 0 ? (si.Count > 0 ? ". " : "") + "Sin datos " + string.Join(" ni ", no) + (Reiniciar ? ": mira otra vez después de reiniciar" : "") : ""); if (si.Count == 0 && !string.IsNullOrEmpty(o.S("error"))) t += " (" + o.S("error").Trim() + ")";
            Di("sensores", no.Count == 0 ? "ok" : "aviso", "Sensores", t);
        });
        if (Puesto) try { M.Lanzar(); } catch { }
    }
    static string Manual(Obj g) { string m = g.S("marca"); return "Puedes bajarlo de la web de " + (m == "otra" ? "su fabricante" : m) + "; el monitor lo detecta solo"; }
    public string Informe() { var b = new StringBuilder("Instalación del " + DateTime.Now.ToString("dd/MM/yyyy HH:mm") + "\r\n\r\n"); lock (Lineas) foreach (var l in Lineas) b.Append(l[1] == "ok" ? "[bien]  " : l[1] == "aviso" ? "[aviso] " : "[mal]   ").Append(l[2]).Append(": ").Append(l[3]).Append("\r\n"); if (Reiniciar) b.Append("\r\nHace falta reiniciar el PC.\r\n"); return b.ToString(); }
}

// La ventana de la instalación. Cada línea es una pieza o un paso.
public class VentanaInstalar : Form
{
    readonly Dictionary<string, Label[]> filas = new Dictionary<string, Label[]>(); readonly TableLayoutPanel tabla; readonly Label titulo, pie; readonly Button abrir, cerrar, salta; volatile bool saltado, acabado; readonly Instalacion I; readonly string informe; public bool Abrir;
    static readonly Color BIEN = Color.FromArgb(24, 128, 56), AVISO = Color.FromArgb(176, 96, 0), MAL = Color.FromArgb(190, 30, 30), GRIS = Color.FromArgb(95, 99, 104);
    public VentanaInstalar(Manos m, string informe)
    {
        this.informe = informe; Text = "Monitor del PC"; Font = new Font("Segoe UI", 10f); BackColor = Color.White; ForeColor = Color.FromArgb(32, 33, 36); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen; AutoScaleMode = AutoScaleMode.Dpi; AutoScaleDimensions = new SizeF(96, 96); ClientSize = new Size(640, 470);
        try { Icon = Icon.ExtractAssociatedIcon(Programa.Exe); } catch { }
        titulo = new Label { Text = "Preparando el monitor para este equipo…", Font = new Font("Segoe UI Semibold", 15f), AutoSize = false, Dock = DockStyle.Top, Height = 58, Padding = new Padding(20, 18, 20, 0) };
        tabla = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Padding = new Padding(18, 8, 18, 0), AutoScroll = true }; tabla.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 28)); tabla.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190)); tabla.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var abajo = new Panel { Dock = DockStyle.Bottom, Height = 62, BackColor = Color.FromArgb(246, 247, 249) };
        pie = new Label { AutoSize = false, Bounds = new Rectangle(20, 10, 350, 42), ForeColor = GRIS, TextAlign = ContentAlignment.MiddleLeft, Text = "No cierres esta ventana." };
        abrir = new Button { Text = "Abrir el monitor", Bounds = new Rectangle(478, 14, 142, 34), Visible = false }; cerrar = new Button { Text = "Cerrar", Bounds = new Rectangle(382, 14, 88, 34), Visible = false }; salta = new Button { Text = "Saltar este paso", Bounds = new Rectangle(478, 14, 142, 34), Visible = false };
        abrir.Click += (o, e) => { Abrir = true; Close(); }; cerrar.Click += (o, e) => Close(); salta.Click += (o, e) => { saltado = true; salta.Enabled = false; };
        abajo.Controls.AddRange(new Control[] { pie, abrir, cerrar, salta }); Controls.Add(tabla); Controls.Add(titulo); Controls.Add(abajo);
        I = new Instalacion(m, (id, es, t, d) => En(() => Fila(id, es, t, d)), () => saltado, si => En(() => { salta.Visible = si && !saltado; }));
        FormClosing += (o, e) => { if (!acabado && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
        Shown += (o, e) => { new Thread(() => { try { I.Hacer(); } catch (Exception x) { En(() => Fila("error", "mal", "Instalación", x.Message)); } try { File.WriteAllText(informe, I.Informe(), new UTF8Encoding(true)); } catch { } acabado = true; En(Fin); }) { IsBackground = true, Name = "instalar" }.Start(); };
    }
    public bool Bien { get { return I.Puesto; } } public bool Acabado { get { return acabado; } }
    void En(Action f) { try { BeginInvoke(f); } catch (InvalidOperationException) { } }
    void Fila(string id, string estado, string t, string d)
    {
        Label[] l; if (!filas.TryGetValue(id, out l))
        {
            l = new[] { new Label { AutoSize = true, Margin = new Padding(0, 6, 0, 6), Font = new Font("Segoe UI Symbol", 10f) }, new Label { AutoSize = true, Margin = new Padding(0, 6, 6, 6), Font = new Font("Segoe UI Semibold", 10f) }, new Label { AutoSize = true, Margin = new Padding(0, 6, 0, 6), MaximumSize = new Size(LogicalToDeviceUnits(368), 0), UseMnemonic = false } };
            filas[id] = l; int f = tabla.RowCount++; tabla.RowStyles.Add(new RowStyle(SizeType.AutoSize)); for (int i = 0; i < 3; i++) tabla.Controls.Add(l[i], i, f);
        }
        l[0].Text = estado == "ok" ? "✓" : estado == "hace" ? "•" : estado == "mal" ? "✕" : "!"; l[0].ForeColor = estado == "ok" ? BIEN : estado == "hace" ? GRIS : estado == "mal" ? MAL : AVISO; l[1].Text = t; l[2].Text = d; l[2].ForeColor = estado == "mal" ? MAL : estado == "aviso" ? AVISO : estado == "hace" ? GRIS : ForeColor; tabla.ScrollControlIntoView(l[2]);
    }
    void Fin()
    {
        salta.Visible = false; titulo.Text = !I.Puesto ? "No se ha podido instalar" : I.Reiniciar ? "Listo. Falta reiniciar el PC" : I.Lineas.Exists(x => x[1] != "ok") ? "Instalado, con algo pendiente" : "Listo para este equipo"; pie.Text = !I.Puesto ? "El detalle está en datos\\instalacion.txt." : I.Reiniciar ? "Puedes abrirlo ya; algunos datos saldrán después de reiniciar." : "Se ha puesto en marcha y arrancará solo con Windows.";
        cerrar.Visible = true; abrir.Visible = I.Puesto; if (!I.Puesto) cerrar.Location = abrir.Location; AcceptButton = I.Puesto ? abrir : cerrar; (I.Puesto ? abrir : cerrar).Focus();
    }
}
