# Prueba la app entera sin tocar nada del PC: carpeta temporal, archivos inventados y, en lugar de Windows, las respuestas
# falsas de falsos.ps1. Lo único real que hace es mover archivos inventados a la Papelera y restaurarlos.
param([int]$Puerto = 7791, [switch]$Dejar)
$ErrorActionPreference = 'Stop'; $PROY = Split-Path $PSScriptRoot; $TMPP = Join-Path $PSScriptRoot "tmp\prueba-$PID"; $APP = "$TMPP\app"; $INV = "$TMPP\falso"
$csc = "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"; $script:bien = 0; $script:mal = 0
function Vale($ok, $que) { if ($ok) { $script:bien++ } else { $script:mal++; Write-Host "MAL  $que" } }
function Hasta([scriptblock]$c, [double]$s = 10) { $cron = [Diagnostics.Stopwatch]::StartNew(); while ($cron.Elapsed.TotalSeconds -lt $s) { if (& $c) { return $true }; [Threading.Thread]::Sleep(100) }; $false }
foreach ($d in 'web', 'modulos', 'datos', 'herramientas\lhm') { $null = [IO.Directory]::CreateDirectory("$APP\$d") }
foreach ($d in 'L', 'PD', 'W\Temp', 'TEMP', 'AP', 'X', 'uni\fotos', 'uni\copias', 'uni\vacia\otra', 'uni\muchos', 'uni2') { $null = [IO.Directory]::CreateDirectory("$INV\$d") }
& "$PROY\construir.ps1" -Salida "$APP\MonitorPC.exe" | Out-Null
& $csc /nologo /target:library "/out:$APP\herramientas\lhm\LibreHardwareMonitorLib.dll" "$PSScriptRoot\LhmFalsa.cs"; & $csc /nologo "/out:$APP\herramientas\PresentMon.exe" "$PSScriptRoot\PresentMonFalso.cs"
Copy-Item "$PROY\web\*" "$APP\web"; Copy-Item "$PROY\modulos\*.ps1" "$APP\modulos"
$falsos = [IO.File]::ReadAllText("$PSScriptRoot\falsos.ps1")
foreach ($m in 'actualizaciones', 'conexion', 'discos', 'fijos', 'limpieza', 'optimizacion', 'seguridad', 'sucesos') {
  $t = [IO.File]::ReadAllText("$APP\modulos\$m.ps1"); $i = [regex]::Match($t, '(?m)^param\([^\n]*\)\r?\n'); if (-not $i.Success) { throw "sin param: $m" }; $c = $i.Index + $i.Length
  $t = $t.Substring(0, $c) + $falsos + $t.Substring($c)
  foreach ($r in @('$env:LOCALAPPDATA', "'$INV\L'"), @('$env:ProgramData', "'$INV\PD'"), @('$env:TEMP', "'$INV\TEMP'"), @('$W = $env:windir', "`$W = '$INV\W'"), @('$env:APPDATA\PrismLauncher', "$INV\AP"), @('$env:windir\Minidump', "$INV\X"), @('C:\NVIDIA', "$INV\X\NV"), @('[Papelera]::Contenido()', '(0,0)'), @('New-Object -ComObject Microsoft.Update.Session', '$null'), @('[Antena]::Estado(2500)', '$null'), @('[Antena]::Historial(4000)', '$null')) { $t = $t.Replace($r[0], $r[1]) }
  [IO.File]::WriteAllText("$APP\modulos\$m.ps1", $t, (New-Object Text.UTF8Encoding $true))
}
$t = [IO.File]::ReadAllText("$APP\modulos\espacio.ps1"); $n = $t.Replace('$exp = New-Object Explorador $p.ruta;', '$exp = New-Object Explorador $p.ruta; $exp.BasePruebas = $p.ruta; $exp.DiasVacias = -1;').Replace('$script:exp = $n;', '$n.BasePruebas = $n.Raiz; $script:exp = $n;'); if (([regex]::Matches($n, 'BasePruebas')).Count -ne 2) { throw 'espacio.ps1 ha cambiado' }; [IO.File]::WriteAllText("$APP\modulos\espacio.ps1", $n, (New-Object Text.UTF8Encoding $true))
$t = [IO.File]::ReadAllText("$APP\modulos\acciones.ps1"); [IO.File]::WriteAllText("$APP\modulos\acciones.ps1", $t.Replace('function Programas-Inicio {', 'function Programas-Inicio { return ,@([ordered]@{ id = "reg|x|Uno"; nombre = "Uno"; activo = $true });').Replace('$null = New-Item -Path $aprob -Force', '$null = 1').Replace('Set-ItemProperty ', '$null = 2 #'), (New-Object Text.UTF8Encoding $true))
[IO.File]::WriteAllText("$APP\datos\config.json", '{"sinStarlink":true,"pruebas":true}')
$z = New-Object Random 5; $g = New-Object byte[] 2500000; $z.NextBytes($g); [IO.File]::WriteAllBytes("$INV\uni\fotos\vídeo ñ.mp4", $g); [IO.File]::WriteAllBytes("$INV\uni\copias\vídeo ñ.mp4", $g); $g2 = New-Object byte[] 55000000; $z.NextBytes($g2); [IO.File]::WriteAllBytes("$INV\uni\grande.iso", $g2)
for ($i = 0; $i -lt 60; $i++) { $b = New-Object byte[] 1100000; $z.NextBytes($b); [IO.File]::WriteAllBytes("$INV\uni\muchos\a$i.bin", $b); [IO.File]::WriteAllBytes("$INV\uni\muchos\b$i.bin", $b) }
[IO.File]::WriteAllText("$INV\TEMP\viejo.tmp", 'x'); (Get-Item "$INV\TEMP\viejo.tmp").LastWriteTime = (Get-Date).AddDays(-30); (Get-Item "$INV\TEMP\viejo.tmp").CreationTime = (Get-Date).AddDays(-30); [IO.File]::WriteAllText("$INV\TEMP\nuevo.tmp", 'x')

# como si el zip viniera descargado de internet: Windows marca cada archivo
Get-ChildItem -LiteralPath $APP -Recurse -File | ForEach-Object { Set-Content -LiteralPath $_.FullName -Stream Zone.Identifier -Value "[ZoneTransfer]`r`nZoneId=3" }
$URLB = "http://localhost:$Puerto"; $script:clave = ''
function Pide($ruta, $cuerpo, $clave = $script:clave, $metodo) {
  $q = [Net.WebRequest]::Create("$URLB$ruta"); $q.Proxy = $null; $q.Timeout = 70000; $q.Method = $(if ($metodo) { $metodo } elseif ($null -ne $cuerpo) { 'POST' } else { 'GET' }); if ($clave) { $q.Headers['X-Pcmon-Clave'] = $clave }
  if ($q.Method -eq 'POST') { $b = [Text.Encoding]::UTF8.GetBytes("$(if ($cuerpo -is [string]) { $cuerpo } else { ConvertTo-Json $cuerpo -Compress -Depth 5 })"); $q.ContentLength = $b.Length; $s = $q.GetRequestStream(); $s.Write($b, 0, $b.Length); $s.Close() }
  try { $r = $q.GetResponse() } catch [Net.WebException] { $r = $_.Exception.Response; if (-not $r) { return @{ cod = 0; t = "$_" } } }
  $t = (New-Object IO.StreamReader $r.GetResponseStream(), ([Text.Encoding]::UTF8)).ReadToEnd(); $o = $null; try { $o = ConvertFrom-Json $t } catch { if ($ruta -like "/api/*" -and $ruta -notlike "/api/ping*" -and [int]$r.StatusCode -eq 200) { Vale $false "JSON roto en ${ruta}: $_" } }; $c = [int]$r.StatusCode; $r.Close(); @{ cod = $c; t = $t; o = $o }
}
function Arranca { $script:proc = Start-Process "$APP\MonitorPC.exe" -ArgumentList '--servidor', '--puerto', $Puerto -NoNewWindow -PassThru; $ok = Hasta { (Pide '/api/ping').t -eq 'ok' } 15; Vale $ok 'arranca'; $script:clave = [regex]::Match((Pide '/').t, 'pcmon-clave" content="([0-9a-f]+)"').Groups[1].Value }
function Ayudantes { @(Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.ProcessId -ne $PID -and "$($_.CommandLine)".Contains("$APP\modulos\ayudante.ps1") }) }
function Esp { (Pide '/api/espacio').o }
function Analiza($r) { Vale ((Pide '/api/espacio/hacer' @{ tipo = 'analizar'; ruta = $r }).cod -eq 200) "pide analizar $r"; if (-not (Hasta { $e = Esp; $e.estado -eq 'listo' -and $e.raiz -eq $r } 30)) { Vale $false "analiza ${r}: $((Pide '/api/espacio').t)" } }
try {
  Arranca; $null = Hasta { -not (Pide '/api/datos?s=resumen').o.cargando } 20; $x = (Pide '/api/datos?s=resumen').o; Vale ($x.cpu.uso -ge 0 -and $x.cpu.hilos.Count -eq [Environment]::ProcessorCount -and $x.procesos.Count -gt 5) 'primera medida completa'
  Vale ($x.cpu.temp -ge 40 -and $x.cpu.vatios -eq 33.3 -and $x.cpu.vcore -eq 1.1 -and $x.lhm) 'sensores falsos'; Vale ((@($x.ventiladores | Where-Object conectado).nombre -join ',') -eq 'CPU Fan,GPU Fan 1') 'ventiladores conectados'
  Vale (@($x.saludDiscos)[0].vida -eq 97 -and $null -eq @($x.saludDiscos)[1].vida) 'salud de discos'
  # --- permisos
  foreach ($r in '/api/apagar', '/api/matar', '/api/espacio/hacer', '/api/limpieza/limpiar', '/api/discos/hacer', '/api/reglas', '/api/energia/activar', '/api/inicio/cambiar', '/api/abrir-carpeta') { Vale ((Pide $r '{}' '').cod -eq 403) "sin clave: $r"; Vale ((Pide $r '{}' 'mala').cod -eq 403) "clave mala: $r" }
  foreach ($r in '/api/apagar', '/api/limpieza/limpiar') { Vale ((Pide $r $null $script:clave 'GET').cod -eq 403) "por GET: $r" }
  Vale ((Pide '/api/matar' @{ nombre = 'lsass' }).cod -eq 400) 'no cierra Windows'; Vale ((Pide '/api/matar' @{ nombre = 'no-existe-xyz' }).cod -eq 400) 'programa que no existe'; Vale ((Pide '/api/abrir-carpeta' @{ ruta = 'calc.exe' }).cod -eq 400) 'carpeta no válida'; Vale ((Pide '/api/energia/activar' @{ guid = 'x' }).cod -eq 400) 'plan no válido'
  foreach ($c in 'basura', '[]', '{', 'null', '{"tipo":{"a":1}}', '{"tipo":"borrarGrandes","id":"x","ids":["; rm",-1,99999999999]}', ('{"tipo":"' + 'a' * 100000 + '"}')) { foreach ($r in '/api/espacio/hacer', '/api/discos/hacer', '/api/limpieza/limpiar', '/api/seguridad/hacer', '/api/conexion/hacer', '/api/optimizacion/hacer', '/api/inicio/cambiar') { $q = Pide $r $c; Vale ($q.cod -in 200, 400, 409) "basura en $r ($($q.cod))" } }
  # --- todas las secciones
  Vale ((Pide '/api/seguridad').o.defender.ok) 'seguridad'; Vale ((Pide '/api/optimizacion').o.comprobaciones.Count -gt 5) 'optimización'; Vale ((Pide '/api/conexion').o.proveedoresDns.Count -eq 5) 'conexión'; Vale (@((Pide '/api/inicio').o).Count -eq 1) 'inicio'; Vale ((Pide '/api/inicio/cambiar' @{ id = 'reg|x|Uno'; activar = $false }).cod -eq 200) 'cambiar inicio'
  Vale ((Pide '/api/info').o.cpu.nombre -eq 'CPU Inventada 9000') 'datos del equipo'; Vale ((Pide '/api/sucesos').o.cuentas.pantallazo -eq 1) 'sucesos'; Vale ((Pide '/api/actualizaciones').o.t -gt 0) 'actualizaciones'; Vale (Hasta { (Pide '/api/smart').o.discos.Count -eq 2 }) 'SMART'
  Vale (@(Ayudantes).Count -eq 1) 'un solo ayudante'
  $x = (Pide "/api/datos?s=resumen").o; Vale ($x.seguridad.sospechosos -ge 0 -and $null -ne $x.seguridad.proteccion) "resumen de seguridad"; Vale ($x.opt.t -gt 0 -and $x.opt.mal -ge 0) "resumen de optimización"; Vale ($x.smart.t -gt 0 -and $x.sucesos.nivel) "resumen de SMART y sucesos"
  # --- limpieza: solo lo viejo de la carpeta inventada
  Vale (Hasta { $o = (Pide '/api/limpieza').o; $o.medido -and -not $o.ocupado }) 'mide limpieza'; $c = (Pide '/api/limpieza').o.cats | Where-Object id -eq 'tempUsuario'; Vale ($c.archivos -eq 1) "un temporal viejo ($($c.archivos))"
  $null = Pide '/api/limpieza/limpiar' @{ ids = @('tempUsuario') }; Vale (Hasta { $o = (Pide '/api/limpieza').o; $o.ultimo -and -not $o.ocupado }) 'limpia'; Vale (-not (Test-Path "$INV\TEMP\viejo.tmp") -and (Test-Path "$INV\TEMP\nuevo.tmp")) 'borra el viejo y deja el nuevo'
  # --- espacio y duplicados
  Analiza "$INV\uni"; $q = (Pide "/api/espacio/carpeta?ruta=$([uri]::EscapeDataString("$INV\uni"))").o; Vale ($q.hijos.Count -ge 3) 'carpetas'; $gr = (Pide '/api/espacio/grandes').o; Vale (@($gr.lista | Where-Object ruta -like '*grande.iso').Count -eq 1) 'archivo grande'
  Vale ((Pide '/api/espacio/hacer' @{ tipo = 'duplicados' }).cod -eq 200) 'pide duplicados'; Vale (Hasta { (Esp).dup.estado -eq 'listo' } 30) 'busca duplicados'; $d = (Pide '/api/espacio/duplicados').o; Vale ($d.grupos.Count -eq 61) "61 grupos ($($d.grupos.Count))"
  $gv = $d.grupos | Where-Object { $_.archivos[0].ruta -like '*mp4' }; $ida = $gv.archivos[0]; $r = Pide '/api/espacio/hacer' @{ tipo = 'borrarDuplicados'; id = $d.id; ids = @($ida.i) }; Vale ($r.cod -eq 200) 'mueve un duplicado'; Vale (Hasta { $e = Esp; -not $e.ocupado -and $e.ultimo.ok -eq 1 }) 'movido'; Vale (-not (Test-Path -LiteralPath $ida.ruta)) 'ya no está'
  $k = (Pide '/api/espacio/hacer' @{ tipo = 'borrarDuplicados'; id = $d.id; ids = @($gv.archivos | ForEach-Object i) }); $null = Hasta { -not (Esp).ocupado }; Vale (@($gv.archivos | Where-Object { Test-Path -LiteralPath $_.ruta }).Count -eq 1) 'la última copia no se puede quitar'
  $reg = @((Pide '/api/espacio/registro').o.lista)[0]; $null = Pide '/api/espacio/hacer' @{ tipo = 'restaurar'; n = $reg.n }; Vale (Hasta { Test-Path -LiteralPath $ida.ruta }) 'restaurado'; Vale ((Get-FileHash -LiteralPath $ida.ruta).Hash -eq (Get-FileHash -LiteralPath $gv.archivos[1].ruta).Hash) 'idéntico'
  Vale ((Pide '/api/espacio/hacer' @{ tipo = 'borrarGrandes'; id = 'otro'; ids = @(1) }).cod -eq 409) 'análisis caducado'
  # --- muerte súbita del monitor mientras mueve 60 archivos: ninguno se pierde y se pueden restaurar todos
  $d = (Pide '/api/espacio/duplicados').o; $ids = @($d.grupos | Where-Object { $_.archivos[0].ruta -like '*\muchos\*' } | ForEach-Object { $_.archivos[0].i }); $null = Pide '/api/espacio/hacer' @{ tipo = 'borrarDuplicados'; id = $d.id; ids = $ids }
  Vale (Hasta { @([IO.Directory]::GetFiles("$INV\uni\muchos")).Count -lt 112 }) 'empieza a mover'; $proc.Kill(); $proc.WaitForExit(); Arranca
  Vale (Hasta { @(Ayudantes).Count -le 1 } 20) 'el ayudante huérfano acaba y se va'; $null = Esp; $quedan = @([IO.Directory]::GetFiles("$INV\uni\muchos")).Count; $l = @((Pide '/api/espacio/registro').o.lista | Where-Object { $_.estado -eq 'papelera' }); Vale ($quedan + $l.Count -eq 120) "muerte súbita: quedan $quedan y apuntados $($l.Count) (de 120)"
  foreach ($y in $l) { $null = Pide '/api/espacio/hacer' @{ tipo = 'restaurar'; n = $y.n } }; Vale (Hasta { @([IO.Directory]::GetFiles("$INV\uni\muchos")).Count -eq 120 } 40) "todos restaurados ($(@([IO.Directory]::GetFiles("$INV\uni\muchos")).Count) de 120)"
  $dif = 0; for ($i = 0; $i -lt 60; $i++) { if ((Get-FileHash "$INV\uni\muchos\a$i.bin").Hash -ne (Get-FileHash "$INV\uni\muchos\b$i.bin").Hash) { $dif++ } }; Vale ($dif -eq 0) 'contenido intacto'
  # --- muere el ayudante: la app sigue y lo vuelve a abrir con el análisis guardado
  $a = @(Ayudantes)[0]; Stop-Process -Id $a.ProcessId -Force; [Threading.Thread]::Sleep(800); Vale ((Pide '/api/datos').o.cpu.uso -ge 0) 'sigue midiendo'; $e = Esp; Vale (@($e.guardados).Count -eq 1) 'análisis guardado'; $null = Pide '/api/espacio/hacer' @{ tipo = 'ver'; ruta = "$INV\uni" }; Vale (Hasta { (Esp).estado -eq 'listo' }) 'se abre sin repetirlo'
  # --- dos a la vez: el segundo se va
  $otro = Start-Process "$APP\MonitorPC.exe" -ArgumentList '--servidor', '--puerto', $Puerto -NoNewWindow -PassThru; Vale ($otro.WaitForExit(8000)) 'el segundo se cierra solo'; Vale ((Pide '/api/ping').t -eq 'ok') 'el primero sigue'
  # --- cierre ordenado
  $null = Pide '/api/datos'; Vale ((Pide '/api/apagar' '').cod -eq 200) 'apagar'; Vale ($proc.WaitForExit(25000)) 'se apaga'; Vale (@(Ayudantes).Count -eq 0) 'sin ayudantes sueltos'; foreach ($n in 'consumo.json', 'historico.json', 'historial.json', 'ventiladores.json', 'cache\ayudante.json') { Vale (Test-Path "$APP\datos\$n") "guarda $n" }
  Vale (@(Get-ChildItem "$APP\datos" -Recurse -Filter *.tmp).Count -eq 0) 'sin temporales'
  $q = Start-Process "$APP\MonitorPC.exe" -ArgumentList '--servidor', '--tarea', '--puerto', $Puerto -NoNewWindow -PassThru; Vale ($q.WaitForExit(6000)) 'apagado por ti: la tarea no lo revive'
  Arranca; Vale (-not (Test-Path "$APP\datos\apagado.txt")) 'abrirlo a mano sí'; $h = (Pide '/api/historial').o; Vale ($h.filas.Count -ge 1) 'recupera la última hora'
  # --- otros equipos: cada uno se finge con equipo.txt (sensores y lo que cuenta Windows)
  foreach ($q in 'amd', 'intel', 'nada', 'roto') {
    $null = Pide '/api/apagar' ''; Vale ($proc.WaitForExit(25000)) "$q`: se apaga el anterior"; [IO.File]::WriteAllText("$APP\herramientas\lhm\equipo.txt", $q); [IO.File]::WriteAllText("$APP\datos\config.json", '{"sinStarlink":true,"pruebas":true,"sinNvml":true}'); [IO.File]::Delete("$APP\datos\cache\info.json"); Arranca
    Vale (Hasta { (Pide '/api/info').o.cpu.nombre } 20) "$q`: datos del equipo"; $I = (Pide '/api/info').o; $null = Pide '/api/datos?s=gpu'; $null = Hasta { (Pide '/api/datos?s=gpu').o.gpu.motores.PSObject.Properties.Name.Count -gt 0 } 8; $x = (Pide '/api/datos?s=gpu').o
    switch ($q) {
      'amd' { Vale ($I.gpu.nombre -eq 'AMD Radeon RX 7800 XT' -and $I.gpu.marca -eq 'AMD' -and @($I.graficas).Count -eq 2 -and -not $I.portatil) "amd: principal $($I.gpu.nombre)"; Vale ($x.gpu.temp -eq 61 -and $x.gpu.uso -eq 87 -and $x.gpu.vatios -eq 241.6 -and $x.gpu.vramMB -eq 6144 -and $x.gpu.mhz -eq 2430 -and $x.gpu.memMhz -eq 2425 -and $x.gpu.ventilador -eq 42) "amd: datos $(ConvertTo-Json $x.gpu -Compress)"; Vale (@($x.temps | Where-Object { $_.id -eq '/gpu-amd/0/temperature/0' }).Count -eq 1 -and @($x.temps | Where-Object { $_.id -eq '/gpu-amd/1/temperature/0' }).Count -eq 0) 'amd: la integrada va con el resto de temperaturas'; Vale ($x.consumo.gpuW -eq 241.6) 'amd: cuenta en el consumo' }
      'intel' { Vale ($I.gpu.integrada -and $I.portatil) 'intel: portátil con integrada'; Vale ($x.cpu.temp -eq 63 -and $x.cpu.vatios -eq 18.2 -and $x.cpu.vcore -eq 0.912) "intel: procesador $($x.cpu.temp)"; Vale (@($x.temps | Where-Object nombre -like '*TjMax*').Count -eq 0) 'intel: la distancia al límite no es una temperatura'; Vale ($x.gpu.uso -eq 12 -and $x.gpu.vatios -eq 2.5 -and $x.gpu.vramMB -ge 0) "intel: gráfica $(ConvertTo-Json $x.gpu -Compress)"; Vale ($x.consumo.gpuW -eq 0 -and $x.consumo.restoW -eq 10) 'intel: sin contar dos veces' }
      'nada' { Vale ($null -eq $I.gpu -and $null -eq $x.gpu) 'sin gráfica'; Vale ($null -eq $x.cpu.temp -and $x.cpu.uso -ge 0) 'sin sensores sigue midiendo' }
      'roto' { Vale ($I.gpu.sinDriver -and $I.gpu.nombre -eq 'Gráfica NVIDIA sin driver' -and $null -eq $x.gpu) 'gráfica sin driver'; Vale (-not $x.lhm -and $x.procesos.Count -gt 5) 'sensores rotos: sigue' }
    }
  }
  # --- ráfaga
  $err = 0; 1..400 | ForEach-Object { if ((Pide '/api/datos').cod -ne 200) { $err++ } }; Vale ($err -eq 0) '400 peticiones seguidas'
  $log = $(if (Test-Path "$APP\datos\monitor.log") { [IO.File]::ReadAllText("$APP\datos\monitor.log") } else { '' }); Vale ($log -notmatch 'CAÍDA|medida:') 'sin fallos de medida en el registro'; if ($mal) { Write-Host $log }
} catch { $script:mal++; Write-Host "MAL  excepción en la línea $($_.InvocationInfo.ScriptLineNumber): $_"; if (Test-Path "$APP\datos\monitor.log") { Write-Host ([IO.File]::ReadAllText("$APP\datos\monitor.log")) } } finally {
  if (-not $Dejar) { if ($proc -and -not $proc.HasExited) { try { $null = Pide '/api/apagar' '' } catch {}; if (-not $proc.WaitForExit(20000)) { $proc.Kill() } }; foreach ($a in (Ayudantes)) { Stop-Process -Id $a.ProcessId -Force }; [Threading.Thread]::Sleep(500); Remove-Item -LiteralPath $TMPP -Recurse -Force -ErrorAction SilentlyContinue }
  else { "Queda en marcha en $URLB ($APP)" }
}
"app entera: $bien bien, $mal mal"; if ($mal) { exit 1 }
