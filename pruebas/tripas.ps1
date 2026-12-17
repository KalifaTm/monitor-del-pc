# Pruebas de las tripas (Pruebas.cs). Todo se queda en pruebas\tmp, dentro del proyecto: nada en otros discos.
$ErrorActionPreference = 'Stop'; $PROY = Split-Path $PSScriptRoot; $T = Join-Path $PSScriptRoot 'tmp\tripas'
if (Test-Path $T) { Remove-Item -LiteralPath $T -Recurse -Force }; $null = New-Item -ItemType Directory -Force "$T\datos"
$csc = "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"; $f = @(Get-ChildItem "$PROY\fuente" -Filter *.cs | ForEach-Object { $_.FullName }) + "$PSScriptRoot\Pruebas.cs"
& $csc /nologo /platform:x64 /unsafe /optimize+ /warn:3 /codepage:65001 /main:Pruebas "/out:$T\tripas.exe" /r:System.dll /r:System.Core.dll /r:System.Xml.dll /r:System.Management.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll $f | Select-String 'error|warning'
if ($LASTEXITCODE -ne 0) { throw 'No compila' }
& "$T\tripas.exe" "$T\datos"; $r = $LASTEXITCODE; Remove-Item -LiteralPath $T -Recurse -Force -ErrorAction SilentlyContinue; exit $r
