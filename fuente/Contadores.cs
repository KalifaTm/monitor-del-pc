// Contadores de rendimiento de Windows (PDH), con nombres en inglés en cualquier idioma.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public class Contadores : IDisposable
{
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQuery(string src, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bufferSize, out uint count, IntPtr buffer);

    const uint FMT_DOUBLE = 0x200, FMT_NOCAP100 = 0x8000, MORE_DATA = 0x800007D2;
    IntPtr query;
    readonly Dictionary<string, IntPtr> contadores = new Dictionary<string, IntPtr>();
    public readonly List<string> Fallidos = new List<string>();

    public Contadores(string[] rutas)
    {
        PdhOpenQuery(null, IntPtr.Zero, out query);
        foreach (var r in rutas)
        {
            IntPtr c;
            if (PdhAddEnglishCounter(query, r, IntPtr.Zero, out c) == 0) contadores[r] = c; else Fallidos.Add(r);
        }
        PdhCollectQueryData(query);
    }

    public void Recoger() { PdhCollectQueryData(query); }

    // Devuelve (instancia, valor) de un contador; con una ruta sin comodín, una sola entrada.
    public List<KeyValuePair<string, double>> Leer(string ruta)
    {
        var lista = new List<KeyValuePair<string, double>>();
        IntPtr c;
        if (!contadores.TryGetValue(ruta, out c)) return lista;
        uint tam = 0, n;
        uint r = PdhGetFormattedCounterArray(c, FMT_DOUBLE | FMT_NOCAP100, ref tam, out n, IntPtr.Zero);
        if (r != MORE_DATA || tam == 0) return lista;
        IntPtr buf = Marshal.AllocHGlobal((int)tam);
        try
        {
            if (PdhGetFormattedCounterArray(c, FMT_DOUBLE | FMT_NOCAP100, ref tam, out n, buf) != 0) return lista;
            int offValor = IntPtr.Size + 8, tamItem = offValor + 8;
            for (int i = 0; i < n; i++)
            {
                IntPtr item = buf + i * tamItem;
                uint estado = (uint)Marshal.ReadInt32(item + IntPtr.Size);
                if (estado > 1) continue; // 0 = válido, 1 = dato nuevo
                string nombre = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item));
                double v = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item + offValor));
                lista.Add(new KeyValuePair<string, double>(nombre, v));
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        return lista;
    }

    // Valor único (contadores sin comodín); NaN si no hay dato.
    public double Uno(string ruta)
    {
        var l = Leer(ruta);
        return l.Count > 0 ? l[0].Value : double.NaN;
    }

    public void Dispose() { if (query != IntPtr.Zero) { PdhCloseQuery(query); query = IntPtr.Zero; } }
}

// Red por programa: escucha en tiempo real el proveedor ETW Microsoft-Windows-Kernel-Network
// (lo mismo que usa el Monitor de recursos) y suma los bytes enviados y recibidos por PID.
// Cubre TCP y UDP (YouTube y muchos juegos van por UDP). Necesita administrador.
