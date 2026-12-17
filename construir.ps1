# Compila MonitorPC.exe con el compilador que ya trae Windows (.NET Framework 4.8): no hace falta instalar nada.
param([string]$Salida = (Join-Path $PSScriptRoot 'MonitorPC.exe'))
$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$f = Join-Path $PSScriptRoot 'fuente'
$a = @('/nologo', '/target:winexe', '/platform:x64', '/unsafe', '/optimize+', '/debug-', '/warn:3', '/codepage:65001', "/out:$Salida", "/win32manifest:$f\app.manifest", '/r:System.dll', '/r:System.Core.dll', '/r:System.Management.dll', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:Microsoft.CSharp.dll')
if (Test-Path "$f\icono.ico") { $a += "/win32icon:$f\icono.ico" }
& $csc $a @(Get-ChildItem $f -Filter *.cs | ForEach-Object { $_.FullName })
if ($LASTEXITCODE -ne 0) { throw "No compila (código $LASTEXITCODE)" }
Copy-Item "$f\app.config" "$Salida.config" -Force
"Compilado: $Salida ($([math]::Round((Get-Item $Salida).Length / 1KB)) KB)"
