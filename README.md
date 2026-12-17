# Monitor del PC

Monitor y optimizador para Windows en una sola app portable: temperaturas, ventiladores, gráfica, FPS de los juegos, discos, red, consumo, limpieza, seguridad y actualizaciones. Se ve en una ventana propia y, cerrada, sigue vigilando sin apenas gastar.

Funciona con procesadores AMD e Intel y con gráficas **NVIDIA, AMD e Intel**. Al instalarla, mira qué piezas tiene el equipo y pone lo que le falte.

## Descargar y usar

1. Descarga `MonitorPC-portable.zip` de la página [Releases](../../releases).
2. Descomprímelo en una carpeta fija (por ejemplo `C:\MonitorPC`).
3. Abre `MonitorPC.exe` y di **Sí** a instalar. Windows pide permiso de administrador una vez.

La instalación:

- detecta el procesador, la placa y las gráficas;
- hace que arranque solo con Windows y pone un icono en el escritorio;
- instala PawnIO (el controlador con el que se leen las temperaturas y los ventiladores) si falta;
- si una gráfica no tiene driver, lo busca en Windows Update;
- comprueba qué sensores responden y lo enseña antes de abrir la app.

Windows puede avisar de que es un programa desconocido porque no está firmado: «Más información» → «Ejecutar de todas formas».

Para quitarlo: `Desinstalar.bat` y borrar la carpeta.

## Qué tiene

Resumen · Procesador · Gráfica y FPS · Memoria · Red y conexión · Consumo y coste · Discos (qué ocupa sitio, duplicados, limpieza, velocidad, salud SMART) · Temperaturas · Ventiladores · Historial · Procesos · Partidas · Inicio de Windows · Salud de Windows · Seguridad · Actualizaciones · Optimización · Alertas.

Nada se borra ni se cambia sin pulsar un botón. Los archivos que quitas desde la sección Discos van a la Papelera y se pueden restaurar desde la app.

## Requisitos

- Windows 10 u 11 de 64 bits (trae .NET Framework 4.8, no hace falta instalar nada).
- El driver normal de la gráfica.

## Privacidad

Todo se queda en el PC: la página solo escucha en `localhost` y los datos se guardan en la carpeta `datos`, junto al programa. La app solo se conecta a internet para la prueba de velocidad (Cloudflare) y para buscar actualizaciones (Windows Update y NVIDIA).

## Compilar desde el código

No hace falta instalar nada: se compila con el compilador que trae Windows.

```powershell
.\construir.ps1      # crea MonitorPC.exe
.\empaquetar.ps1     # crea MonitorPC-portable.zip (necesita la carpeta herramientas, ver herramientas\LEEME.md)
```

Pruebas (con un equipo inventado, sin tocar nada del PC):

```powershell
.\pruebas\tripas.ps1
.\pruebas\probar.ps1
```

## Cómo está hecho

- `fuente\` — el programa en C# (.NET Framework 4.8): mide, guarda el historial, avisa y sirve la página.
- `modulos\` — un ayudante en PowerShell que solo se abre cuando una sección lo necesita y se cierra después.
- `web\monitor.html` — la ventana (una sola página, sin bibliotecas externas).
- `herramientas\` — programas de terceros que se incluyen en el zip de la Release (no están en el repositorio).

## Programas de terceros

| Programa | Para qué | Licencia |
|---|---|---|
| [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) | temperaturas, ventiladores, consumo | MPL-2.0 |
| [PawnIO](https://github.com/namazso/PawnIO) ([módulos](https://github.com/namazso/PawnIO.Modules), [instalador](https://github.com/namazso/PawnIO.Setup)) | controlador para leer esos sensores | GPL-2.0 (módulos: LGPL-2.1) |
| [PresentMon](https://github.com/GameTechDev/PresentMon) (Intel) | FPS de los juegos | MIT |
| [smartmontools](https://www.smartmontools.org) (`smartctl`, `drivedb.h`) | salud de los discos | GPL-2.0 |
| [DiskSpd](https://github.com/microsoft/diskspd) (Microsoft) | prueba de velocidad de los discos | MIT |

LibreHardwareMonitorLib usa además BlackSharp, DiskInfoToolkit y RAMSPDToolkit (MPL-2.0), HidSharp (Apache-2.0) y bibliotecas de .NET (MIT).

Cada uno pertenece a sus autores y se reparte sin cambios, con su propia licencia: los textos están en la carpeta [`licencias`](licencias/LEEME.txt), junto con la dirección de su código fuente.

## Licencia

Monitor del PC se publica con licencia [MIT](LICENSE): puedes usarlo, cambiarlo y repartirlo, manteniendo el aviso de copyright.
