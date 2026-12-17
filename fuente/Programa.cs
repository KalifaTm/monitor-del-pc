// MonitorPC.exe
//   (sin nada)        abre la ventana; si el monitor no está en marcha, lo arranca
//   --servidor        el monitor en sí (lo lanza la tarea programada al iniciar sesión)
//   --instalar        crea la tarea programada y el acceso directo (pide permiso de administrador una vez)
//   --desinstalar     los quita; los datos se quedan en la carpeta
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

[assembly: AssemblyTitle("Monitor del PC")]
[assembly: AssemblyProduct("Monitor del PC")]
[assembly: AssemblyVersion("2.0.0.0")]

public static class Programa
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int MessageBox(IntPtr h, string t, string c, uint f);
    [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr p, IntPtr min, IntPtr max);
    [DllImport("kernel32.dll")] static extern bool SetProcessInformation(IntPtr p, int clase, uint[] dato, int tam);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    public static readonly int Pid = Process.GetCurrentProcess().Id;
    public static readonly string Exe = Assembly.GetExecutingAssembly().Location, Raiz = Path.GetDirectoryName(Exe);
    const string TAREA = "MonitorPC", NOMBRE = "Monitor del PC"; static int puerto = 7780; static string datos;

    static string Arg(string[] a, string n) { int i = Array.IndexOf(a, n); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
    [STAThread]
    public static int Main(string[] a)
    {
        int p; if (int.TryParse(Arg(a, "--puerto"), out p)) puerto = p; datos = Arg(a, "--datos");
        try
        {
            if (Array.IndexOf(a, "--servidor") >= 0) return Servir(Array.IndexOf(a, "--tarea") >= 0);
            if (Array.IndexOf(a, "--instalar") >= 0) return Instalar(a);
            if (Array.IndexOf(a, "--desinstalar") >= 0) return Desinstalar(a);
            return Abrir();
        }
        catch (Exception e) { if (Array.IndexOf(a, "--servidor") < 0) MessageBox(IntPtr.Zero, e.Message, NOMBRE, 0x10); return 1; }
    }

    // ---------- el monitor ----------
    static Nucleo N; static Servidor W;
    static int Servir(bool tarea)
    {
        string dir = datos ?? Path.Combine(Raiz, "datos"), apagado = Path.Combine(dir, "apagado.txt");
        if (tarea) { long t; if (long.TryParse(Util.Leer(apagado), out t) && Math.Abs(t - Util.Ms(Sistema.Arranque)) < 180000) return 0; }   // lo apagó el usuario: hasta el próximo arranque no se rearranca solo
        try { File.Delete(apagado); } catch { }
        bool nuevo; using (var m = new Mutex(true, @"Local\MonitorPC-" + puerto, out nuevo))
        {
            if (!nuevo || Responde()) return 0;
            var baja = new uint[] { 1, 1, 1 }; try { SetProcessInformation(GetCurrentProcess(), 4, baja, 12); } catch { }   // modo de bajo consumo de Windows: núcleos eficientes y sin turbo
            try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            N = new Nucleo(Raiz, dir); N.RecuperarPlan();
            AppDomain.CurrentDomain.UnhandledException += (o, e) => Caida("" + e.ExceptionObject);
            W = new Servidor(N, puerto); W.Abrir();
            var med = new Thread(() => { try { N.Bucle(); } catch (Exception e) { Caida("medidor: " + e); } }, 512 * 1024) { Name = "medidor" }; med.Start();
            var son = new Thread(N.Son.Bucle, 256 * 1024) { IsBackground = true, Name = "sonda" }; son.Start();
            Microsoft.Win32.SystemEvents.SessionEnding += (o, e) => { N.Parar(); W.Salir(); med.Join(4000); };   // Windows se apaga: guardar
            W.Esperar();
            N.Parar(); W.Cerrar(); med.Join(15000); N.Ayu.Terminar();
            if (W.Apagado) Util.IntentaGuardar(apagado, Util.Ms(Sistema.Arranque).ToString());
            return 0;
        }
    }
    static int caido;
    static void Caida(string que)
    {
        if (Interlocked.Exchange(ref caido, 1) == 1) return;
        try { N.Anota("CAÍDA: " + que); } catch { }
        try { N.GuardarTodo(); } catch { }
        Environment.Exit(1);   // la tarea programada lo vuelve a arrancar en 5 minutos como mucho
    }
    public static void SoltarMemoria() { GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce; GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); SetProcessWorkingSetSize(GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1)); }

    // ---------- abrir la ventana ----------
    static bool Responde() { try { using (var c = new TcpClient()) return c.ConnectAsync("127.0.0.1", puerto).Wait(400) && c.Connected; } catch { return false; } }
    static int Correr(string exe, string arg, out string sal)
    {
        var i = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe), arg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using (var p = Process.Start(i)) { string er = ""; p.ErrorDataReceived += (o, e) => er += e.Data; p.BeginErrorReadLine(); sal = p.StandardOutput.ReadToEnd(); p.WaitForExit(); sal += er; return p.ExitCode; }
    }
    static bool TareaMia() { string s; return Correr("schtasks.exe", "/query /tn " + TAREA + " /xml", out s) == 0 && s.IndexOf(System.Security.SecurityElement.Escape(Exe), StringComparison.OrdinalIgnoreCase) >= 0; }
    static int Abrir()
    {
        if (!Responde())
        {
            string s, d = datos ?? Path.Combine(Raiz, "datos"), no = Path.Combine(d, "sin-instalar.txt"); Directory.CreateDirectory(d); try { File.Delete(Path.Combine(d, "apagado.txt")); } catch { }
            bool mia = datos == null && TareaMia();
            if (!mia && datos == null && !File.Exists(no))
            {
                int q = MessageBox(IntPtr.Zero, "¿Instalar el monitor en este PC?\n\nSí: mira qué piezas tiene este equipo y pone lo que necesite: el arranque con Windows, PawnIO (el controlador con el que se leen las temperaturas y los ventiladores) y, si la gráfica no tiene driver, el de Windows Update. Windows pedirá permiso de administrador una vez. Se quita con «Desinstalar.bat».\n\nNo: se abre ahora, sin instalar nada y sin esos sensores.", NOMBRE, 0x23);
                if (q == 2) return 0; if (q == 6) { if (Elevar("--instalar") == 2) return 0; mia = TareaMia(); } else File.WriteAllText(no, "El usuario prefirió no instalarlo. Borra este archivo para que vuelva a preguntar.");
            }
            if (!mia || Correr("schtasks.exe", "/run /tn " + TAREA, out s) != 0) Process.Start(new ProcessStartInfo(Exe, "--servidor --puerto " + puerto + (datos == null ? "" : " --datos \"" + datos + "\"")) { UseShellExecute = false, CreateNoWindow = true });
            for (int i = 0; i < 75 && !Responde(); i++) Thread.Sleep(200);
            if (!Responde()) { MessageBox(IntPtr.Zero, "El monitor no ha arrancado. Mira datos\\monitor.log.", NOMBRE, 0x10); return 1; }
        }
        string url = "http://localhost:" + puerto + "/";
        foreach (var f in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
        { string e = Path.Combine(f, @"Microsoft\Edge\Application\msedge.exe"); if (File.Exists(e)) { Process.Start(new ProcessStartInfo(e, "--app=" + url + " --window-size=1320,880") { UseShellExecute = false }); return 0; } }
        Process.Start(url); return 0;
    }

    // ---------- instalar y desinstalar ----------
    static int Elevar(string que)   // código de salida, o -1 si dijo que no al permiso
    {
        string arg = que + " --usuario \"" + Environment.UserDomainName + "\\" + Environment.UserName + "\" --escritorio \"" + Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) + "\" --elevado";
        try { using (var p = Process.Start(new ProcessStartInfo(Exe, arg) { UseShellExecute = true, Verb = "runas" })) { p.WaitForExit(); return p.ExitCode; } } catch (System.ComponentModel.Win32Exception) { return -1; }
    }
    static bool Elevado { get { using (var id = System.Security.Principal.WindowsIdentity.GetCurrent()) return new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator); } }
    public static string XmlTarea(string usuario)
    {
        Func<string, string> e = System.Security.SecurityElement.Escape;
        return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n<RegistrationInfo><Description>Monitor del PC: arranca al iniciar sesión.</Description></RegistrationInfo>\r\n"
            + "<Triggers><LogonTrigger><Repetition><Interval>PT5M</Interval><StopAtDurationEnd>false</StopAtDurationEnd></Repetition><Enabled>true</Enabled><UserId>" + e(usuario) + "</UserId></LogonTrigger></Triggers>\r\n"
            + "<Principals><Principal id=\"A\"><UserId>" + e(usuario) + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>\r\n"
            + "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><AllowHardTerminate>true</AllowHardTerminate><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>7</Priority><Enabled>true</Enabled></Settings>\r\n"
            + "<Actions Context=\"A\"><Exec><Command>" + e(Exe) + "</Command><Arguments>--servidor --tarea</Arguments><WorkingDirectory>" + e(Raiz) + "</WorkingDirectory></Exec></Actions>\r\n</Task>";
    }
    static string Acceso(string escritorio) { return Path.Combine(escritorio, NOMBRE + ".lnk"); }
    // LibreHardwareMonitorLib lee el procesador y la placa a través de PawnIO: en un PC nuevo no está
    static bool HayPawnIO()
    {
        foreach (var v in new[] { Microsoft.Win32.RegistryView.Registry64, Microsoft.Win32.RegistryView.Registry32 })
            using (var b = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, v)) using (var k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO")) if (k != null) return true;
        return false;
    }
    // las manos de verdad del instalador (Instalador.cs decide qué hace falta)
    sealed class ManosWindows : Manos
    {
        readonly string usuario, escritorio; public ManosWindows(string u, string e) : base(Programa.Raiz) { usuario = u; escritorio = e; }
        public override void Arranque()
        {
            string s, d = Path.Combine(Raiz, "datos"); Directory.CreateDirectory(d); foreach (var f in new[] { "sin-instalar.txt", "apagado.txt" }) try { File.Delete(Path.Combine(d, f)); } catch { }
            ApagarElNuestro();   // si ya estaba abierto (sin instalar, o de una carpeta vieja), tiene que arrancar de nuevo con permisos
            try { File.Delete(Path.Combine(d, "apagado.txt")); } catch { }
            string x = Path.Combine(d, "tarea.xml"); File.WriteAllText(x, XmlTarea(usuario), Encoding.Unicode); int r = Correr("schtasks.exe", "/create /f /tn " + TAREA + " /xml \"" + x + "\"", out s); File.Delete(x); if (r != 0) throw new Exception("no se ha podido crear la tarea: " + s);
            try
            {
                var t = Type.GetTypeFromProgID("WScript.Shell"); object sh = Activator.CreateInstance(t), l = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { Acceso(escritorio) }); var tl = l.GetType();
                foreach (var k in new[] { new[] { "TargetPath", Exe }, new[] { "WorkingDirectory", Programa.Raiz }, new[] { "Description", NOMBRE } }) tl.InvokeMember(k[0], BindingFlags.SetProperty, null, l, new object[] { k[1] }); tl.InvokeMember("Save", BindingFlags.InvokeMethod, null, l, null);
            }
            catch (Exception) { }   // sin icono también funciona: se abre con MonitorPC.exe
        }
        public override bool HayPawnIO() { return Programa.HayPawnIO(); }
        public override int PonerPawnIO()
        {
            string f = Path.Combine(Raiz, @"herramientas\PawnIO_setup.exe"); if (!File.Exists(f)) return -2;
            using (var p = Process.Start(new ProcessStartInfo(f, "-install -silent") { UseShellExecute = false, CreateNoWindow = true })) return p.WaitForExit(120000) ? p.ExitCode : -1;
        }
        public override void Lanzar() { string s; Correr("schtasks.exe", "/run /tn " + TAREA, out s); }
    }
    // solo el monitor nuevo crea este cerrojo: así no se apaga otro programa que use el mismo puerto
    static bool NuestroEnMarcha() { try { using (Mutex.OpenExisting(@"Local\MonitorPC-" + puerto, System.Security.AccessControl.MutexRights.Synchronize)) return true; } catch (UnauthorizedAccessException) { return true; } catch { return false; } }
    static void ApagarElNuestro()
    {
        if (!NuestroEnMarcha() || !Responde()) return;
        try
        {
            string url = "http://localhost:" + puerto; using (var w = new WebClient { Proxy = null, Encoding = Encoding.UTF8 }) { var m = Regex.Match(w.DownloadString(url + "/"), "name=\"pcmon-clave\" content=\"([0-9a-f]+)\""); if (m.Success) { w.Headers["X-Pcmon-Clave"] = m.Groups[1].Value; w.UploadString(url + "/api/apagar", ""); } }
        }
        catch { }
        for (int i = 0; i < 150 && NuestroEnMarcha(); i++) Thread.Sleep(200);
    }
    static int Instalar(string[] a)
    {
        if (!Elevado) { if (Array.IndexOf(a, "--elevado") >= 0) return 1; int r = Elevar("--instalar"); return r == 0 ? Abrir() : r == 2 ? 0 : 1; }
        string u = Arg(a, "--usuario") ?? Environment.UserDomainName + "\\" + Environment.UserName, esc = Arg(a, "--escritorio") ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        Directory.CreateDirectory(Path.Combine(Raiz, "datos")); System.Windows.Forms.Application.EnableVisualStyles();
        using (var v = new VentanaInstalar(new ManosWindows(u, esc), Path.Combine(Raiz, @"datos\instalacion.txt"))) { System.Windows.Forms.Application.Run(v); int r = !v.Bien ? 1 : v.Abrir ? 0 : 2; return r == 0 && Array.IndexOf(a, "--elevado") < 0 ? Abrir() : r; }   // 0 = instalado y abrir, 2 = instalado sin abrir
    }
    static int Desinstalar(string[] a)
    {
        if (!Elevado) { if (Array.IndexOf(a, "--elevado") >= 0) return 1; Elevar("--desinstalar"); MessageBox(IntPtr.Zero, TareaMia() ? "No se ha desinstalado." : "Desinstalado. Tus datos siguen en la carpeta «datos»; si no los quieres, borra la carpeta entera.", NOMBRE, 0x40); return 0; }
        ApagarElNuestro(); string s; if (TareaMia()) Correr("schtasks.exe", "/delete /f /tn " + TAREA, out s);
        string esc = Arg(a, "--escritorio") ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory); try { File.Delete(Acceso(esc)); } catch { }
        return 0;
    }
}
