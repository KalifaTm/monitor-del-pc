// Lecturas directas a Windows (sin WMI y casi sin contadores de rendimiento): CPU, memoria, procesos, discos,
// red y planes de energía. Una vuelta completa cuesta 1-3 ms.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

public static class Util
{
    public static readonly DateTime EPOCA = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    public static long Ms(DateTime f) { return (long)(f.ToUniversalTime() - EPOCA).TotalMilliseconds; }
    public static long MsAhora() { return (long)(DateTime.UtcNow - EPOCA).TotalMilliseconds; }
    public static DateTime DeMs(double ms) { return EPOCA.AddMilliseconds(ms).ToLocalTime(); }
    public static double? R(double? v, int dec = 1) { return v == null || double.IsNaN(v.Value) || double.IsInfinity(v.Value) ? (double?)null : Math.Round(v.Value, dec); }
    public static double? MaxN(double? a, double? b) { return b == null ? a : a == null || b > a ? b : a; }
    // se escribe en un temporal y se cambia de nombre: si se corta a medias no se estropea el archivo bueno
    public static void Guardar(string arch, string texto)
    {
        string tmp = arch + ".tmp";
        using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None)) { var b = new UTF8Encoding(false).GetBytes(texto); f.Write(b, 0, b.Length); f.Flush(true); }
        if (File.Exists(arch)) { try { File.Replace(tmp, arch, null, true); return; } catch (IOException) { } catch (UnauthorizedAccessException) { } File.Copy(tmp, arch, true); File.Delete(tmp); }
        else File.Move(tmp, arch);
    }
    public static bool IntentaGuardar(string arch, string texto) { try { Guardar(arch, texto); return true; } catch { return false; } }
    public static string Leer(string arch) { try { return File.Exists(arch) ? File.ReadAllText(arch) : null; } catch { return null; } }
}

public sealed class Proc { public int Pid; public string Nombre; public long Crea, Cpu, Io, Ram, Ws; public double DCpu, DIo; public bool Nuevo; }

public sealed unsafe class Sistema
{
    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int clase, byte* buf, int tam, out int hace);
    [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
    [StructLayout(LayoutKind.Sequential)] struct MEMST { public uint dwLength, dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExt; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMST m);
    [StructLayout(LayoutKind.Sequential)] struct PERFINF { public uint cb; public UIntPtr CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable, SystemCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize; public uint HandleCount, ProcessCount, ThreadCount; }
    [DllImport("psapi.dll")] static extern bool GetPerformanceInfo(ref PERFINF p, uint cb);

    public static readonly int Nucleos = Environment.ProcessorCount;
    public static double EncendidoS { get { return GetTickCount64() / 1000.0; } }
    public static DateTime Arranque { get { return DateTime.Now.AddMilliseconds(-(double)GetTickCount64()); } }

    // ---- CPU: tiempos de cada hilo desde la vuelta anterior ----
    long[] antCpu;
    public double Uso, Nucleo, Usuario, Interrup; public double[] UsoHilo = new double[Nucleos];
    public void LeerCpu()
    {
        int n = Nucleos, tam = 48 * n, hace; var buf = stackalloc byte[tam];
        if (NtQuerySystemInformation(8, buf, tam, out hace) != 0) return;
        var ah = new long[n * 5]; for (int c = 0; c < n; c++) { var p = (long*)(buf + 48 * c); for (int k = 0; k < 5; k++) ah[c * 5 + k] = p[k]; }
        if (antCpu != null)
        {
            double sId = 0, sKe = 0, sUs = 0, sIn = 0, sTo = 0;
            for (int c = 0; c < n; c++)
            {
                double id = ah[c * 5] - antCpu[c * 5], ke = ah[c * 5 + 1] - antCpu[c * 5 + 1], us = ah[c * 5 + 2] - antCpu[c * 5 + 2], inn = ah[c * 5 + 3] + ah[c * 5 + 4] - antCpu[c * 5 + 3] - antCpu[c * 5 + 4];
                double to = ke + us; if (to <= 0) continue;   // el tiempo de núcleo incluye el de reposo
                UsoHilo[c] = Math.Max(0, Math.Min(100, 100 * (1 - id / to)));
                sId += id; sKe += ke; sUs += us; sIn += inn; sTo += to;
            }
            if (sTo > 0) { Uso = Math.Max(0, 100 * (1 - sId / sTo)); Nucleo = Math.Max(0, 100 * (sKe - sId) / sTo); Usuario = 100 * sUs / sTo; Interrup = 100 * sIn / sTo; }
        }
        antCpu = ah;
    }

    // ---- memoria ----
    public double RamTotal, RamLibre, Comprometida, Limite, Paginado, NoPaginado; public int NProc, NHilos, NIdent;
    public void LeerRam()
    {
        var m = new MEMST(); m.dwLength = (uint)Marshal.SizeOf(m); if (GlobalMemoryStatusEx(ref m)) { RamTotal = m.ullTotalPhys; RamLibre = m.ullAvailPhys; }
        var p = new PERFINF(); p.cb = (uint)Marshal.SizeOf(p);
        if (GetPerformanceInfo(ref p, p.cb)) { double pg = (double)p.PageSize; Comprometida = (double)p.CommitTotal * pg; Limite = (double)p.CommitLimit * pg; Paginado = (double)p.KernelPaged * pg; NoPaginado = (double)p.KernelNonpaged * pg; NProc = (int)p.ProcessCount; NHilos = (int)p.ThreadCount; NIdent = (int)p.HandleCount; }
    }

    // ---- procesos: una sola llamada da CPU, memoria privada y disco de todos ----
    byte[] bufP = new byte[512 * 1024]; readonly Dictionary<int, Proc> procs = new Dictionary<int, Proc>(); long antT;
    public double SegProc; public string NombreDe(int pid) { Proc p; return pid <= 4 && pid > 0 ? "System" : procs.TryGetValue(pid, out p) ? p.Nombre : null; }
    public IEnumerable<Proc> Procesos { get { return procs.Values; } }
    readonly HashSet<int> vivos = new HashSet<int>(); readonly List<int> fuera = new List<int>();
    public bool LeerProcesos()
    {
        int hace = 0, r = 0;
        for (int i = 0; i < 6; i++)
        {
            fixed (byte* b = bufP) r = NtQuerySystemInformation(5, b, bufP.Length, out hace);
            if (r != unchecked((int)0xC0000004)) break;
            bufP = new byte[Math.Max(bufP.Length * 2, hace + 65536)];
        }
        if (r != 0) return false;
        long t = System.Diagnostics.Stopwatch.GetTimestamp(); double dt = antT == 0 ? 0 : (t - antT) / (double)System.Diagnostics.Stopwatch.Frequency; antT = t; SegProc = dt;
        vivos.Clear();
        fixed (byte* b = bufP)
        {
            byte* p = b;
            while (true)
            {
                int pid = (int)*(long*)(p + 80); long crea = *(long*)(p + 32), cpu = *(long*)(p + 40) + *(long*)(p + 48), io = *(long*)(p + 232) + *(long*)(p + 240);
                Proc x;
                if (!procs.TryGetValue(pid, out x) || x.Crea != crea)
                {
                    int largo = *(ushort*)(p + 56); char* ptr = *(char**)(p + 64);
                    string n = pid == 0 ? "Idle" : ptr == null ? "?" : new string(ptr, 0, largo / 2);
                    if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 4);
                    x = new Proc { Pid = pid, Nombre = string.Intern(n), Crea = crea, Cpu = cpu, Io = io, Nuevo = true }; procs[pid] = x; x.DCpu = 0; x.DIo = 0;
                }
                else { x.DCpu = dt > 0 ? Math.Max(0, (cpu - x.Cpu) / 1e7 / dt * 100) : 0; x.DIo = dt > 0 ? Math.Max(0, (io - x.Io) / dt) : 0; x.Cpu = cpu; x.Io = io; x.Nuevo = false; }
                x.Ram = *(long*)(p + 8); x.Ws = *(long*)(p + 144);
                vivos.Add(pid);
                uint sig = *(uint*)p; if (sig == 0) break; p += sig;
            }
        }
        fuera.Clear(); foreach (var k in procs.Keys) if (!vivos.Contains(k)) fuera.Add(k);
        foreach (var k in fuera) procs.Remove(k);
        return true;
    }
}

// Actividad de cada disco físico (el mismo contador que usa el Administrador de tareas). No despierta discos dormidos.
public sealed unsafe class DiscosActividad
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFile(string n, uint acc, uint share, IntPtr sec, uint disp, uint flags, IntPtr tpl);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr i, int ni, byte* o, int no, out int hace, IntPtr ov);
    public sealed class D { public int Num; public string Letras = ""; public double Activo, Lee, Escribe, Iops, LatL, LatE; public int Cola; internal long[] Ant; }
    public readonly List<D> Lista = new List<D>(); DateTime busca = DateTime.MinValue;
    static bool Pedir(string ruta, uint code, byte* o, int no) { using (var h = CreateFile(ruta, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) { int x; return !h.IsInvalid && DeviceIoControl(h, code, IntPtr.Zero, 0, o, no, out x, IntPtr.Zero); } }
    public void Olvidar() { busca = DateTime.MinValue; }
    public void Leer()
    {
        var b = stackalloc byte[128];
        if ((DateTime.UtcNow - busca).TotalSeconds >= 60)
        {
            busca = DateTime.UtcNow; var letras = new Dictionary<int, string>();
            foreach (var u in DriveInfo.GetDrives())
            {
                if (u.DriveType != DriveType.Fixed && u.DriveType != DriveType.Removable) continue;
                string l = u.Name.Substring(0, 2); if (!Pedir(@"\\.\" + l, 0x2D1080, b, 12)) continue;
                int num = *(int*)(b + 4); string s; letras[num] = letras.TryGetValue(num, out s) ? s + " " + l : l;
            }
            for (int n = 0; n < 24; n++)
            {
                var d = Lista.Find(x => x.Num == n); bool hay = Pedir(@"\\.\PhysicalDrive" + n, 0x70020, b, 128);
                if (hay && d == null) { d = new D { Num = n }; Lista.Add(d); } else if (!hay && d != null) { Lista.Remove(d); continue; }
                if (d != null) { string s; d.Letras = letras.TryGetValue(n, out s) ? s : ""; }
            }
            Lista.Sort((x, y) => x.Num - y.Num);
        }
        foreach (var d in Lista)
        {
            if (!Pedir(@"\\.\PhysicalDrive" + d.Num, 0x70020, b, 128)) { busca = DateTime.MinValue; continue; }
            var v = new long[] { *(long*)b, *(long*)(b + 8), *(long*)(b + 16), *(long*)(b + 24), *(long*)(b + 32), *(uint*)(b + 40), *(uint*)(b + 44), *(long*)(b + 56) }; d.Cola = *(int*)(b + 48);
            var a = d.Ant; d.Ant = v; if (a == null) continue;
            double dt = v[7] - a[7]; if (dt <= 0) continue; double s = dt / 1e7, nl = (uint)(v[5] - a[5]), ne = (uint)(v[6] - a[6]);
            d.Lee = Math.Max(0, v[0] - a[0]) / s; d.Escribe = Math.Max(0, v[1] - a[1]) / s; d.Iops = (nl + ne) / s;
            d.Activo = Math.Max(0, Math.Min(100, 100 * (1 - (v[4] - a[4]) / dt)));
            d.LatL = nl > 0 ? (v[2] - a[2]) / 1e4 / nl : 0; d.LatE = ne > 0 ? (v[3] - a[3]) / 1e4 / ne : 0;
        }
    }
}

public sealed class RedActividad
{
    public sealed class T { public string Nombre, Id; public NetworkInterface I; public double Baja, Sube, Mbps; public long Errores; internal long R = -1, E; }
    public List<T> Lista = new List<T>(); public string Puerta; DateTime busca = DateTime.MinValue; long ant;
    static readonly Regex FUERA = new Regex("isatap|Teredo|Loopback|WAN Miniport|Pseudo|Wi-Fi Direct|Kernel Debug", RegexOptions.IgnoreCase);
    public void Leer()
    {
        if ((DateTime.UtcNow - busca).TotalSeconds >= 60)
        {
            busca = DateTime.UtcNow; var nueva = new List<T>(); string puerta = null;
            foreach (var i in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (i.OperationalStatus != OperationalStatus.Up || i.NetworkInterfaceType == NetworkInterfaceType.Loopback || i.NetworkInterfaceType == NetworkInterfaceType.Tunnel || FUERA.IsMatch(i.Description)) continue;
                var v = Lista.Find(x => x.Id == i.Id) ?? new T { Id = i.Id }; v.I = i; v.Nombre = i.Description; v.Mbps = i.Speed / 1e6; nueva.Add(v);
                if (puerta == null) foreach (var g in i.GetIPProperties().GatewayAddresses) if (g.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && g.Address.ToString() != "0.0.0.0") { puerta = g.Address.ToString(); break; }
            }
            nueva.Sort((a, b) => b.Mbps.CompareTo(a.Mbps)); Lista = nueva; Puerta = puerta;
        }
        long t = System.Diagnostics.Stopwatch.GetTimestamp(); double s = ant == 0 ? 0 : (t - ant) / (double)System.Diagnostics.Stopwatch.Frequency; ant = t;
        foreach (var x in Lista)
        {
            try
            {
                var e = x.I.GetIPStatistics(); long r = e.BytesReceived, w = e.BytesSent;
                if (x.R >= 0 && s > 0) { x.Baja = Math.Max(0, r - x.R) / s; x.Sube = Math.Max(0, w - x.E) / s; }
                x.R = r; x.E = w; x.Errores = e.IncomingPacketsWithErrors + e.OutgoingPacketsWithErrors;
            }
            catch { busca = DateTime.MinValue; }
        }
    }
    public static long Conexiones()
    {
        long n = 0; var g = IPGlobalProperties.GetIPGlobalProperties();
        try { n += g.GetTcpIPv4Statistics().CurrentConnections; } catch { } try { n += g.GetTcpIPv6Statistics().CurrentConnections; } catch { }
        return n;
    }
}

// Planes de energía (powrprof.dll: sin lanzar powercfg)
public static class Energia
{
    [DllImport("powrprof.dll")] static extern uint PowerEnumerate(IntPtr r, IntPtr esquema, IntPtr sub, uint flags, uint i, ref Guid g, ref uint tam);
    [DllImport("powrprof.dll", CharSet = CharSet.Unicode)] static extern uint PowerReadFriendlyName(IntPtr r, ref Guid g, IntPtr sub, IntPtr set, byte[] b, ref uint tam);
    [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr r, out IntPtr g);
    [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr r, ref Guid g);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
    public static string Activo() { IntPtr p; if (PowerGetActiveScheme(IntPtr.Zero, out p) != 0) return null; try { return ((Guid)Marshal.PtrToStructure(p, typeof(Guid))).ToString(); } finally { LocalFree(p); } }
    public static List<object> Planes()
    {
        var l = new List<object>(); string act = Activo();
        for (uint i = 0; i < 64; i++)
        {
            var g = Guid.Empty; uint n = 16; if (PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16, i, ref g, ref n) != 0) break;
            uint t = 1024; var b = new byte[t]; string nom = PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, b, ref t) == 0 ? Encoding.Unicode.GetString(b, 0, (int)t).TrimEnd('\0') : g.ToString();
            l.Add(new Obj("guid", g.ToString(), "nombre", nom, "activo", g.ToString() == act));
        }
        return l;
    }
    public static void Activar(string guid)
    {
        Guid g; if (!Guid.TryParseExact(guid ?? "", "D", out g)) throw new Exception("plan no válido");
        if (!Planes().Exists(x => ((Obj)x).S("guid") == g.ToString())) throw new Exception("ese plan no existe");
        if (PowerSetActiveScheme(IntPtr.Zero, ref g) != 0) throw new Exception("Windows no pudo cambiar el plan");
    }
    public static string Rendimiento()
    {
        var p = Planes();
        foreach (var re in new[] { "Máximo rendimiento|Ultimate", "Alto rendimiento|High performance" }) foreach (Obj x in p) if (Regex.IsMatch(x.S("nombre"), re, RegexOptions.IgnoreCase)) return x.S("guid");
        return null;
    }
}
