// Pantallas encendidas, con sus hercios actuales y máximos (sección Optimización).
using System; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class PantallasOpt {
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
  public struct DISPLAY_DEVICE { public int cb; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString; public int StateFlags;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey; }
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
  public struct DEVMODE { [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
    public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra; public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
    public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
    public short dmLogPixels; public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency, dmICMMethod, dmICMIntent,
    dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight; }
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string dev, int i, ref DISPLAY_DEVICE dd, int flags);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string dev, int modo, ref DEVMODE dm);
  // una fila por pantalla encendida: nombre, gráfica, monitor, ancho, alto, Hz, Hz máx. a esa resolución, ancho máx., alto máx.
  public static List<object[]> Leer() {
    var r = new List<object[]>();
    for (int i = 0; i < 16; i++) {
      var a = new DISPLAY_DEVICE(); a.cb = Marshal.SizeOf(a);
      if (!EnumDisplayDevices(null, i, ref a, 0)) break;
      if ((a.StateFlags & 1) == 0) continue;   // no está en el escritorio
      var m = new DISPLAY_DEVICE(); m.cb = Marshal.SizeOf(m); string monitor = "";
      if (EnumDisplayDevices(a.DeviceName, 0, ref m, 0)) monitor = m.DeviceString;
      var act = new DEVMODE(); act.dmSize = (short)Marshal.SizeOf(act);
      if (!EnumDisplaySettings(a.DeviceName, -1, ref act)) continue;
      int maxHz = 0, maxW = 0, maxH = 0;
      var dm = new DEVMODE(); dm.dmSize = (short)Marshal.SizeOf(dm);
      for (int j = 0; EnumDisplaySettings(a.DeviceName, j, ref dm); j++) {
        if (dm.dmPelsWidth == act.dmPelsWidth && dm.dmPelsHeight == act.dmPelsHeight && dm.dmDisplayFrequency > maxHz) maxHz = dm.dmDisplayFrequency;
        if ((long)dm.dmPelsWidth * dm.dmPelsHeight > (long)maxW * maxH) { maxW = dm.dmPelsWidth; maxH = dm.dmPelsHeight; }
      }
      r.Add(new object[] { a.DeviceName, a.DeviceString, monitor, act.dmPelsWidth, act.dmPelsHeight, act.dmDisplayFrequency, maxHz, maxW, maxH });
    }
    return r;
  }
}
