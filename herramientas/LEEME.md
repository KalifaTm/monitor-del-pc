# herramientas

Esta carpeta no se sube al repositorio: son programas de terceros. `empaquetar.ps1` los mete en el zip de la Release.
Para compilar el zip completo, pon aquí estos archivos, descargados de sus páginas oficiales:

| Archivo | De dónde |
|---|---|
| `lhm\LibreHardwareMonitorLib.dll` y sus DLL (BlackSharp.Core, DiskInfoToolkit, HidSharp, RAMSPDToolkit-NDD, System.Buffers, System.Memory, System.Numerics.Vectors, System.Runtime.CompilerServices.Unsafe) | `LibreHardwareMonitor.zip` de https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases (probado con 0.9.6) |
| `PawnIO_setup.exe` | https://github.com/namazso/PawnIO.Setup/releases (probado con 2.2.0) |
| `PresentMon.exe` | https://github.com/GameTechDev/PresentMon/releases (la versión de consola) |
| `smartctl.exe` y `drivedb.h` | https://www.smartmontools.org (instalador de Windows) |
| `diskspd.exe` | https://github.com/microsoft/diskspd/releases (la de x64) |

Sin ellos la app funciona igual, pero sin esas partes: temperaturas y ventiladores, FPS, salud SMART y prueba de velocidad.
