// Gráfica NVIDIA por NVML (la biblioteca que usa nvidia-smi por dentro): sin tener un nvidia-smi siempre abierto.
// Si el driver se reinstala, la lectura falla y se vuelve a conectar sola al minuto.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

public sealed class Nvml
{
    const string D = "nvml.dll";
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadLibrary(string f);
    [DllImport(D)] static extern int nvmlInit_v2(); [DllImport(D)] static extern int nvmlShutdown();
    [DllImport(D)] static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out IntPtr h);
    [DllImport(D)] static extern int nvmlDeviceGetTemperature(IntPtr h, int s, out uint t);
    [StructLayout(LayoutKind.Sequential)] struct Uso { public uint Gpu, Mem; } [StructLayout(LayoutKind.Sequential)] struct Mem { public ulong Total, Libre, Usada; }
    [DllImport(D)] static extern int nvmlDeviceGetUtilizationRates(IntPtr h, out Uso u);
    [DllImport(D)] static extern int nvmlDeviceGetMemoryInfo(IntPtr h, out Mem m);
    [DllImport(D)] static extern int nvmlDeviceGetPowerUsage(IntPtr h, out uint mw); [DllImport(D)] static extern int nvmlDeviceGetEnforcedPowerLimit(IntPtr h, out uint mw);
    [DllImport(D)] static extern int nvmlDeviceGetFanSpeed(IntPtr h, out uint p); [DllImport(D)] static extern int nvmlDeviceGetClockInfo(IntPtr h, int tipo, out uint mhz);
    [DllImport(D)] static extern int nvmlDeviceGetPerformanceState(IntPtr h, out int p);
    [DllImport(D)] static extern int nvmlDeviceGetCurrentClocksThrottleReasons(IntPtr h, out ulong r);
    [DllImport(D)] static extern int nvmlDeviceGetCurrPcieLinkGeneration(IntPtr h, out uint g); [DllImport(D)] static extern int nvmlDeviceGetCurrPcieLinkWidth(IntPtr h, out uint w);
    [DllImport(D)] static extern int nvmlDeviceGetEncoderUtilization(IntPtr h, out uint u, out uint us); [DllImport(D)] static extern int nvmlDeviceGetDecoderUtilization(IntPtr h, out uint u, out uint us);

    IntPtr h; bool listo, hay = true; DateTime otra = DateTime.MinValue;
    public bool Hay { get { return listo; } } public void Quitar() { hay = false; }
    bool Abrir()
    {
        if (listo) return true; if (!hay || DateTime.UtcNow < otra) return false; otra = DateTime.UtcNow.AddSeconds(60);
        try
        {
            bool ok = false;
            foreach (var r in new[] { Path.Combine(Environment.SystemDirectory, "nvml.dll"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"NVIDIA Corporation\NVSMI\nvml.dll") })
                if (File.Exists(r) && LoadLibrary(r) != IntPtr.Zero) { ok = true; break; }
            if (!ok) return false;   // sin driver de NVIDIA: se vuelve a mirar cada minuto (por si se está instalando)
            if (nvmlInit_v2() != 0) return false;
            if (nvmlDeviceGetHandleByIndex_v2(0, out h) != 0) { nvmlShutdown(); return false; }
            listo = true; return true;
        }
        catch (DllNotFoundException) { return false; } catch (EntryPointNotFoundException) { hay = false; return false; } catch (BadImageFormatException) { hay = false; return false; }
    }
    static object N(int r, double v) { return r == 0 ? (object)v : null; }
    // todo = false: solo lo que hace falta con la ventana cerrada
    public Obj Leer(bool todo)
    {
        if (!Abrir()) return null;
        uint a, b; Uso u; Mem m; var o = new Obj();
        int r = nvmlDeviceGetTemperature(h, 0, out a);
        if (r == 999 || r == 15 || r == 9 || r == 1) { try { nvmlShutdown(); } catch { } listo = false; return null; }   // desconocido, gráfica perdida, driver descargado o sin iniciar
        o["temp"] = N(r, a);
        r = nvmlDeviceGetUtilizationRates(h, out u); o["uso"] = N(r, u.Gpu); o["usoMem"] = N(r, u.Mem);
        r = nvmlDeviceGetMemoryInfo(h, out m); o["vramMB"] = N(r, Math.Round(m.Usada / 1048576.0));
        r = nvmlDeviceGetPowerUsage(h, out a); o["vatios"] = N(r, Math.Round(a / 1000.0, 2));
        if (!todo) return o;
        r = nvmlDeviceGetEnforcedPowerLimit(h, out a); o["vatiosLim"] = N(r, Math.Round(a / 1000.0, 2));
        r = nvmlDeviceGetFanSpeed(h, out a); o["ventilador"] = N(r, a);
        r = nvmlDeviceGetClockInfo(h, 0, out a); o["mhz"] = N(r, a); r = nvmlDeviceGetClockInfo(h, 2, out a); o["memMhz"] = N(r, a);
        int ps; r = nvmlDeviceGetPerformanceState(h, out ps); o["pstate"] = r == 0 && ps < 16 ? "P" + ps : null;
        ulong l = 0; try { if (nvmlDeviceGetCurrentClocksThrottleReasons(h, out l) != 0) l = 0; } catch (EntryPointNotFoundException) { } o["limita"] = (long)l;
        r = nvmlDeviceGetCurrPcieLinkGeneration(h, out a); int r2 = nvmlDeviceGetCurrPcieLinkWidth(h, out b); o["pcie"] = r == 0 && r2 == 0 ? "Gen " + a + " x" + b : null;
        r = nvmlDeviceGetEncoderUtilization(h, out a, out b); o["codifica"] = N(r, a); r = nvmlDeviceGetDecoderUtilization(h, out a, out b); o["decodifica"] = N(r, a);
        return o;
    }
    public void Cerrar() { if (listo) { try { nvmlShutdown(); } catch { } listo = false; } }
}
