// Red por programa: escucha en tiempo real el proveedor ETW Microsoft-Windows-Kernel-Network (lo mismo que usa el
// Monitor de recursos) y suma los bytes por PID. Cubre TCP y UDP. Necesita administrador. No cuenta el tráfico local.
// El código del evento lee directamente de la memoria: con una descarga a tope llegan miles por segundo.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public sealed unsafe class RedProcesos : IDisposable
{
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern uint StartTrace(out ulong handle, string name, IntPtr props);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern uint ControlTrace(ulong handle, string name, IntPtr props, uint code);
    [DllImport("advapi32.dll")] static extern uint EnableTraceEx2(ulong handle, ref Guid provider, uint code, byte level, ulong anyKw, ulong allKw, uint timeout, IntPtr param);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "OpenTraceW", SetLastError = true)] static extern ulong OpenTrace(IntPtr logfile);
    [DllImport("advapi32.dll")] static extern uint ProcessTrace(ulong[] handles, uint count, IntPtr start, IntPtr end);
    [DllImport("advapi32.dll")] static extern uint CloseTrace(ulong handle);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void RetroEvento(byte* evento);

    const string NOMBRE = "MonitorPC-Red";
    static Guid KERNEL_NETWORK = new Guid("7DD42A49-5329-4832-8DFD-43D979153A88");
    const int TAM_PROPS = 120 + 1024;
    ulong sesion, lector; IntPtr logfile, nombrePtr; RetroEvento retro; System.Threading.Thread hilo;
    readonly object cerrojo = new object(); Dictionary<int, long[]> cuentas = new Dictionary<int, long[]>(), otra = new Dictionary<int, long[]>(); DateTime desde = DateTime.UtcNow;
    public string Error = ""; public long Eventos, Todos; public volatile bool Viva;

    static IntPtr Propiedades()
    {
        IntPtr p = Marshal.AllocHGlobal(TAM_PROPS); for (int i = 0; i < TAM_PROPS; i++) Marshal.WriteByte(p, i, 0);
        Marshal.WriteInt32(p, 0, TAM_PROPS); Marshal.WriteInt32(p, 40, 1); Marshal.WriteInt32(p, 44, 0x20000);   // tamaño, reloj QPC, WNODE_FLAG_TRACED_GUID
        Marshal.WriteInt32(p, 48, 64); Marshal.WriteInt32(p, 64, 0x100); Marshal.WriteInt32(p, 68, 2); Marshal.WriteInt32(p, 116, 120);   // búfer KB, tiempo real, entrega cada 2 s, posición del nombre
        return p;
    }
    public bool Iniciar()
    {
        IntPtr props = Propiedades();
        try
        {
            ControlTrace(0, NOMBRE, props, 1);   // si quedó una sesión de un arranque anterior, pararla
            Marshal.FreeHGlobal(props); props = Propiedades();
            uint r = StartTrace(out sesion, NOMBRE, props);
            if (r != 0) { sesion = 0; Error = "StartTrace " + r + (r == 5 ? " (hace falta administrador)" : ""); return false; }
            r = EnableTraceEx2(sesion, ref KERNEL_NETWORK, 1, 4, 0x30, 0, 0, IntPtr.Zero);   // palabras clave IPv4 | IPv6
            if (r != 0) { Error = "EnableTraceEx2 " + r; Parar(); return false; }
        }
        finally { Marshal.FreeHGlobal(props); }
        // EVENT_TRACE_LOGFILEW (x64, 448 bytes): LoggerName en 8, ProcessTraceMode en 28, EventRecordCallback en 424
        retro = Evento; logfile = Marshal.AllocHGlobal(448); for (int i = 0; i < 448; i++) Marshal.WriteByte(logfile, i, 0);
        nombrePtr = Marshal.StringToHGlobalUni(NOMBRE); Marshal.WriteIntPtr(logfile, 8, nombrePtr); Marshal.WriteInt32(logfile, 28, 0x100 | 0x10000000);
        Marshal.WriteIntPtr(logfile, 424, Marshal.GetFunctionPointerForDelegate(retro));
        lector = OpenTrace(logfile);
        if (lector == ulong.MaxValue) { Error = "OpenTrace " + Marshal.GetLastWin32Error(); lector = 0; Parar(); return false; }
        Viva = true;
        hilo = new System.Threading.Thread(() => { try { uint r = ProcessTrace(new[] { lector }, 1, IntPtr.Zero, IntPtr.Zero); Error = "ProcessTrace terminó: " + r; } catch (Exception e) { Error = e.Message; } Viva = false; }, 256 * 1024);
        hilo.IsBackground = true; hilo.Name = "red"; hilo.Start();
        return true;
    }
    // EVENT_RECORD (x64): Id en 40, UserDataLength en 86, UserData en 96. Datos: PID (0), tamaño (4), destino (8), origen (12 o 24 en IPv6)
    void Evento(byte* e)
    {
        Todos++;
        bool sube, v6;
        switch (*(ushort*)(e + 40))
        {
            case 10: case 42: sube = true; v6 = false; break;
            case 11: case 43: sube = false; v6 = false; break;
            case 26: case 58: sube = true; v6 = true; break;
            case 27: case 59: sube = false; v6 = true; break;
            default: return;
        }
        int largo = *(ushort*)(e + 86); byte* d = *(byte**)(e + 96);
        if (d == null || largo < (v6 ? 40 : 16)) return;
        if (!v6) { if (d[8] == 127 || d[12] == 127) return; } else if (Bucle(d + 8) || Bucle(d + 24)) return;
        int pid = *(int*)d; long tam = *(uint*)(d + 4);
        lock (cerrojo)
        {
            long[] c; if (!cuentas.TryGetValue(pid, out c)) { if (cuentas.Count > 20000) return; c = new long[2]; cuentas[pid] = c; }
            c[sube ? 1 : 0] += tam; Eventos++;
        }
    }
    static bool Bucle(byte* d) { return *(ulong*)d == 0 && *(ulong*)(d + 8) == 0x0100000000000000UL; }
    // bytes por PID desde la última lectura [recibidos, enviados]; el diccionario vale hasta la lectura siguiente
    public Dictionary<int, long[]> Leer(out double segundos)
    {
        lock (cerrojo) { var r = cuentas; otra.Clear(); cuentas = otra; otra = r; var ahora = DateTime.UtcNow; segundos = (ahora - desde).TotalSeconds; desde = ahora; return r; }
    }
    public void Parar()
    {
        if (lector != 0) { CloseTrace(lector); lector = 0; }
        if (sesion != 0) { IntPtr p = Propiedades(); ControlTrace(sesion, null, p, 1); Marshal.FreeHGlobal(p); sesion = 0; }
    }
    public void Dispose()
    {
        Parar(); if (hilo != null) hilo.Join(3000);
        if (logfile != IntPtr.Zero) { Marshal.FreeHGlobal(logfile); logfile = IntPtr.Zero; }
        if (nombrePtr != IntPtr.Zero) { Marshal.FreeHGlobal(nombrePtr); nombrePtr = IntPtr.Zero; }
    }
}
