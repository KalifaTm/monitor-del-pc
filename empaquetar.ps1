# Hace MonitorPC-portable.zip: la app lista para copiar a otro PC, SIN tus datos.
param([string]$Salida = (Join-Path $PSScriptRoot 'MonitorPC-portable.zip'))
$ErrorActionPreference = 'Stop'; Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
& "$PSScriptRoot\construir.ps1"
$base = $PSScriptRoot.TrimEnd('\'); $l = @('MonitorPC.exe', 'MonitorPC.exe.config', 'Instalar.bat', 'Desinstalar.bat', 'LEEME.txt', 'LICENSE')
foreach ($d in 'web', 'modulos', 'herramientas', 'licencias') { $l += Get-ChildItem -LiteralPath "$base\$d" -Recurse -File | ForEach-Object { $_.FullName.Substring($base.Length + 1) } }
if (Test-Path -LiteralPath $Salida) { [IO.File]::Delete($Salida) }
$z = [IO.Compression.ZipFile]::Open($Salida, 'Create')
try { foreach ($f in $l) { $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, "$base\$f", ('MonitorPC/' + $f.Replace('\', '/'))) } } finally { $z.Dispose() }
"$Salida ($([math]::Round((Get-Item $Salida).Length / 1MB, 1)) MB, $($l.Count) archivos)"
if (-not (Test-Path "$base\herramientas\lhm\LibreHardwareMonitorLib.dll")) { 'Aviso: sin herramientas\lhm no habrá temperaturas del procesador ni ventiladores.' }
if (-not (Test-Path "$base\herramientas\PawnIO_setup.exe")) { "Aviso: sin herramientas\PawnIO_setup.exe, en un PC nuevo no habrá temperatura del procesador ni ventiladores." }
