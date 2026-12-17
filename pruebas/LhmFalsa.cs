// Biblioteca de sensores inventada, con la misma forma que LibreHardwareMonitorLib: para probar sin permisos ni hardware.
using System; using System.Collections.Generic;
namespace LibreHardwareMonitor.Hardware
{
    public enum HardwareType { Cpu, GpuNvidia, GpuAmd, GpuIntel, Memory, Motherboard, SuperIO, Storage }
    public enum SensorType { Voltage, Temperature, Load, Fan, Control, Power, Level, Data, Factor, Clock, SmallData }
    public sealed class Identifier { readonly string t; public Identifier(string t) { this.t = t; } public override string ToString() { return t; } }
    public interface ISensor { string Name { get; } Identifier Identifier { get; } SensorType SensorType { get; } float? Value { get; } }
    public interface IHardware { string Name { get; } HardwareType HardwareType { get; } IHardware[] SubHardware { get; } ISensor[] Sensors { get; } void Update(); }
    class S : ISensor { public string n, i; public SensorType t; public float? v; public string Name { get { return n; } } public Identifier Identifier { get { return new Identifier(i); } } public SensorType SensorType { get { return t; } } public float? Value { get { return v; } } }
    class H : IHardware
    {
        public string n; public HardwareType t; public List<IHardware> sub = new List<IHardware>(); public List<ISensor> s = new List<ISensor>(); public static int Veces;
        public string Name { get { return n; } } public HardwareType HardwareType { get { return t; } } public IHardware[] SubHardware { get { return sub.ToArray(); } } public ISensor[] Sensors { get { return s.ToArray(); } }
        public void Update() { Veces++; foreach (S x in s) if (x.t == SensorType.Temperature && x.n == "Core (Tctl/Tdie)") x.v = 40 + Veces % 5; }
        public H Con(string n, string i, SensorType t, float? v) { s.Add(new S { n = n, i = i, t = t, v = v }); return this; }
    }
    public class Computer
    {
        public bool IsCpuEnabled { get; set; } public bool IsGpuEnabled { get; set; } public bool IsMemoryEnabled { get; set; } public bool IsMotherboardEnabled { get; set; } public bool IsStorageEnabled { get; set; } public bool IsControllerEnabled { get; set; }
        readonly List<IHardware> l = new List<IHardware>(); public IList<IHardware> Hardware { get { return l; } } public void Close() { l.Clear(); }
        // equipo.txt, junto a la biblioteca, dice qué equipo se finge; sin él, el de siempre (con NVIDIA)
        string Fingido() { string f = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(Computer).Assembly.Location), "equipo.txt"); return System.IO.File.Exists(f) ? System.IO.File.ReadAllText(f).Trim() : ""; }
        public void Open()
        {
            string q = Fingido(); if (q == "roto") throw new Exception("controlador inventado que falla"); if (q == "nada") return;
            if (q == "amd")   // sobremesa Ryzen con integrada y una Radeon suelta
            {
                l.Add(new H { n = "AMD Ryzen Falso", t = HardwareType.Cpu }.Con("Core (Tctl/Tdie)", "/amdcpu/0/temperature/2", SensorType.Temperature, 52).Con("Package", "/amdcpu/0/power/0", SensorType.Power, 60));
                l.Add(new H { n = "AMD Radeon(TM) Graphics", t = HardwareType.GpuAmd }.Con("GPU Core", "/gpu-amd/0/temperature/0", SensorType.Temperature, 44).Con("GPU Core", "/gpu-amd/0/load/0", SensorType.Load, 1).Con("GPU Core", "/gpu-amd/0/power/0", SensorType.Power, 9).Con("GPU Memory Total", "/gpu-amd/0/smalldata/2", SensorType.SmallData, 512));
                l.Add(new H { n = "AMD Radeon RX 7800 XT", t = HardwareType.GpuAmd }.Con("GPU Core", "/gpu-amd/1/temperature/0", SensorType.Temperature, 61).Con("GPU Hot Spot", "/gpu-amd/1/temperature/7", SensorType.Temperature, 78).Con("GPU Core", "/gpu-amd/1/clock/0", SensorType.Clock, 2430).Con("GPU Memory", "/gpu-amd/1/clock/2", SensorType.Clock, 2425).Con("GPU Core", "/gpu-amd/1/load/0", SensorType.Load, 87).Con("GPU Core", "/gpu-amd/1/power/0", SensorType.Power, 180).Con("GPU Package", "/gpu-amd/1/power/3", SensorType.Power, 241.6f).Con("GPU PPT", "/gpu-amd/1/power/2", SensorType.Power, 230).Con("GPU Fan", "/gpu-amd/1/fan/0", SensorType.Fan, 1430).Con("GPU Fan", "/gpu-amd/1/control/0", SensorType.Control, 42).Con("GPU Memory Used", "/gpu-amd/1/smalldata/0", SensorType.SmallData, 6144).Con("GPU Memory Total", "/gpu-amd/1/smalldata/2", SensorType.SmallData, 16384));
                var m = new H { n = "Placa Falsa", t = HardwareType.Motherboard }; m.sub.Add(new H { n = "NCT", t = HardwareType.SuperIO }.Con("Fan #1", "/lpc/nct/fan/0", SensorType.Fan, 0).Con("Fan #2", "/lpc/nct/fan/1", SensorType.Fan, 980)); l.Add(m); return;
            }
            if (q == "intel")   // portátil con la gráfica del procesador y sin ventiladores a la vista
            {
                l.Add(new H { n = "Intel Core Falso", t = HardwareType.Cpu }.Con("CPU Core #1", "/intelcpu/0/temperature/0", SensorType.Temperature, 58).Con("CPU Package", "/intelcpu/0/temperature/2", SensorType.Temperature, 63).Con("CPU Core #1 Distance to TjMax", "/intelcpu/0/temperature/3", SensorType.Temperature, 42).Con("Core Max", "/intelcpu/0/temperature/5", SensorType.Temperature, 60).Con("CPU Package", "/intelcpu/0/power/0", SensorType.Power, 18.2f).Con("CPU Core", "/intelcpu/0/voltage/0", SensorType.Voltage, 0.912f));
                l.Add(new H { n = "Intel(R) Iris(R) Xe Graphics", t = HardwareType.GpuIntel }.Con("GPU Power", "/gpu-intel-integrated/PCI_x/power/0", SensorType.Power, 2.5f).Con("D3D 3D", "/gpu-intel-integrated/PCI_x/load/3", SensorType.Load, 12.4f).Con("D3D Shared Memory Used", "/gpu-intel-integrated/PCI_x/smalldata/3", SensorType.SmallData, 900)); return;
            }
            l.Add(new H { n = "CPU Falsa", t = HardwareType.Cpu }.Con("Core (Tctl/Tdie)", "/amdcpu/0/temperature/2", SensorType.Temperature, 41).Con("Package", "/amdcpu/0/power/0", SensorType.Power, 33.3f));
            var p = new H { n = "Placa Falsa", t = HardwareType.Motherboard }; p.sub.Add(new H { n = "ITE", t = HardwareType.SuperIO }.Con("VRM MOS", "/lpc/it/temperature/1", SensorType.Temperature, 50).Con("CPU Fan", "/lpc/it/fan/0", SensorType.Fan, 1200).Con("System Fan", "/lpc/it/fan/1", SensorType.Fan, 0).Con("Vcore", "/lpc/it/voltage/0", SensorType.Voltage, 1.1f)); l.Add(p);
            l.Add(new H { n = "GPU Falsa", t = HardwareType.GpuNvidia }.Con("GPU Core", "/gpu-nvidia/0/temperature/0", SensorType.Temperature, 45).Con("GPU Hot Spot", "/gpu-nvidia/0/temperature/2", SensorType.Temperature, 55).Con("GPU Fan 1", "/gpu-nvidia/0/fan/1", SensorType.Fan, 0).Con("GPU Fan 1", "/gpu-nvidia/0/control/1", SensorType.Control, 0));
            l.Add(new H { n = "SSD Falso", t = HardwareType.Storage }.Con("Temperature", "/ata/0/temperature/0", SensorType.Temperature, 33).Con("Life", "/ata/0/level/1", SensorType.Level, 97).Con("Power On Hours", "/ata/0/factor/2", SensorType.Factor, 5000));
            l.Add(new H { n = "SSD Raro", t = HardwareType.Storage }.Con("Temperature", "/ata/1/temperature/0", SensorType.Temperature, float.NaN).Con("Life", "/ata/1/level/1", SensorType.Level, 0).Con("Power On Hours", "/ata/1/factor/2", SensorType.Factor, 0));
        }
    }
}
