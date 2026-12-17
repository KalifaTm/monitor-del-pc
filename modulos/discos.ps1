# Hilo de salud ampliada (smartctl), velocidad (DiskSpd) y optimización (la de Windows).
#  - smartctl solo lee; la prueba corta la hace el propio disco y también solo lee.
#  - DiskSpd escribe únicamente en un archivo nuevo dentro de una carpeta nueva con nombre único; al acabar se borra ese archivo.
#  - Un SSD nunca se desfragmenta (solo TRIM). Un disco mecánico con SMART malo no se toca.
param($estado, $raiz)
$ErrorActionPreference = 'SilentlyContinue'
function Ms($fecha) { [int64](($fecha.ToUniversalTime() - [datetime]'1970-01-01').TotalMilliseconds) }
function Json($o) { ConvertTo-Json -InputObject $o -Depth 6 -Compress }
$sctl = Join-Path $estado.herramientas 'smartctl.exe'; $dspd = Join-Path $estado.herramientas 'diskspd.exe'
$archVel = Join-Path $raiz 'discos-velocidad.json'; $archTmp = Join-Path $raiz 'discos-prueba-en-curso.txt'
$RE_PRUEBA = '^[A-Z]:\\pcmonitor-prueba-[0-9a-f]{32}$'
$discos = @(); $unidades = @(); $ocupado = $null; $ultimo = $null; $errorTxt = $null; $tareaWin = $null; $leidoT = 0; $velocidad = @{}
if (Test-Path -LiteralPath $archVel) { try { foreach ($v in (ConvertFrom-Json ([IO.File]::ReadAllText($archVel)))) { $velocidad[$v.letra] = $v } } catch {} }

# Borra el archivo de prueba y su carpeta. Solo acepta el nombre exacto que genera este script; la carpeta, solo si queda vacía.
function Quitar-Prueba($dir) {
  if ("$dir" -cnotmatch $RE_PRUEBA) { return }
  if ([IO.Directory]::Exists($dir) -and ([IO.File]::GetAttributes($dir) -band [IO.FileAttributes]::ReparsePoint)) { return }   # si alguien la cambió por un enlace, no se toca
  for ($i = 0; $i -lt 20 -and [IO.Directory]::Exists($dir); $i++) {
    try { [IO.File]::Delete("$dir\prueba.dat"); [IO.Directory]::Delete($dir, $false) } catch { Start-Sleep -Milliseconds 250 }
  }
  if (-not [IO.Directory]::Exists($dir)) { [IO.File]::Delete($archTmp) }
}
if (Test-Path -LiteralPath $archTmp) { Quitar-Prueba ([IO.File]::ReadAllText($archTmp).Trim()) }   # si la última vez se fue la luz a medias

function Publicar {
  $estado.discosJson = Json ([ordered]@{ t = $script:leidoT; hay = (Test-Path -LiteralPath $sctl); error = $script:errorTxt; tarea = $script:tareaWin; juego = [bool]$estado.juegoNombre
      discos = @($script:discos); unidades = @($script:unidades); ocupado = $script:ocupado; velocidad = @($velocidad.Values | Sort-Object { $_.letra }); ultimo = $script:ultimo })
}
function Lanzar($exe, $arg) {
  $i = New-Object Diagnostics.ProcessStartInfo $exe, $arg
  $i.UseShellExecute = $false; $i.CreateNoWindow = $true; $i.RedirectStandardOutput = $true; $i.StandardOutputEncoding = [Text.Encoding]::UTF8
  [Diagnostics.Process]::Start($i)
}
# Espera a un programa lanzado por nosotros; con «cancelar» lo para. Devuelve @{ codigo; texto; cancelado }
function Esperar-A($p, [int]$maxS) {
  $lee = $p.StandardOutput.ReadToEndAsync(); $fin = (Get-Date).AddSeconds($maxS); $can = $false
  while (-not $p.WaitForExit(250)) {
    if ($estado.discosCancelar -or -not $estado.seguir -or (Get-Date) -gt $fin) { $can = $true; try { $p.Kill() } catch {}; [void]$p.WaitForExit(5000); break }
  }
  $txt = ''; if ($lee.Wait(5000)) { $txt = $lee.Result }
  $c = $(if ($can) { -1 } else { $p.ExitCode }); $p.Dispose()
  @{ codigo = $c; texto = $txt; cancelado = $can }
}
function Smartctl($arg) { $r = Esperar-A (Lanzar $sctl $arg) 40; try { $r.json = ConvertFrom-Json $r.texto } catch {}; $r }

function Leer-Disco([int]$n, $medio) {
  $j = (Smartctl "-j -n standby -a /dev/sd$([char](97 + $n))").json
  if (-not $j -or -not $j.model_name) { return $null }
  $o = [ordered]@{ num = $n; serie = $j.serial_number; firmware = $j.firmware_version; rpm = $(if ($j.rotation_rate) { $j.rotation_rate } else { $null }); horas = $j.power_on_time.hours; encendidos = $j.power_cycle_count; temp = $j.temperature.current
    vida = $null; reserva = $null; escritoTB = $null; leidoTB = $null; apagadosMal = $null; erroresMedia = $null; avisoCritico = $null; salud = $j.smart_status.passed; puedeTest = $false; minutosTest = 2; test = [ordered]@{ estado = 'nada'; pct = $null; horas = $null } }
  if ($null -ne $j.endurance_used.current_percent) { $o.vida = [math]::Max(0, 100 - $j.endurance_used.current_percent) }
  if ($null -ne $j.spare_available.current_percent) { $o.reserva = $j.spare_available.current_percent }
  $nv = $j.nvme_smart_health_information_log
  if ($nv) {
    $o.escritoTB = [math]::Round($nv.data_units_written * 512000 / 1e12, 2); $o.leidoTB = [math]::Round($nv.data_units_read * 512000 / 1e12, 2)
    $o.apagadosMal = $nv.unsafe_shutdowns; $o.erroresMedia = $nv.media_errors; $o.avisoCritico = $nv.critical_warning
    $o.puedeTest = [bool]$j.nvme_optional_admin_commands.self_test
    $s = $j.nvme_self_test_log
    if ($s.current_self_test_operation.value) { $o.test.estado = 'en marcha'; $o.test.pct = $s.current_self_test_completion_percent }
    elseif ($s.table) { $u = @($s.table)[0]; $v = $u.self_test_result.value; $o.test.estado = $(if ($v -eq 0) { 'ok' } elseif ($v -in 1, 2, 3, 4, 8, 9) { 'interrumpida' } else { 'fallo' }); $o.test.horas = $u.power_on_hours }
  } else {
    foreach ($a in $j.ata_smart_attributes.table) {
      $un = $(switch -Regex ("$($a.name)") { 'LBAs' { 512 } '32MiB' { 32MB } 'GiB' { 1GB } default { 0 } })
      if ($un -and $a.id -eq 241) { $o.escritoTB = [math]::Round($a.raw.value * $un / 1e12, 2) }
      if ($un -and $a.id -eq 242) { $o.leidoTB = [math]::Round($a.raw.value * $un / 1e12, 2) }
      if ("$($a.name)" -match 'Unsafe_Shutdown|Unexpect') { $o.apagadosMal = $a.raw.value }
    }
    $o.puedeTest = [bool]$j.ata_smart_data.capabilities.self_tests_supported
    $s = $j.ata_smart_data.self_test; if ($s.polling_minutes.short) { $o.minutosTest = $s.polling_minutes.short }
    $u = @($j.ata_smart_self_test_log.standard.table)[0]
    if ($null -ne $s.status.value -and ($s.status.value -shr 4) -eq 15) { $o.test.estado = 'en marcha'; if ($null -ne $s.status.remaining_percent) { $o.test.pct = 100 - $s.status.remaining_percent } }
    elseif ($u) { $v = $u.status.value -shr 4; $o.test.estado = $(if ($v -eq 0) { 'ok' } elseif ($v -in 1, 2) { 'interrumpida' } else { 'fallo' }); $o.test.horas = $u.lifetime_hours }
  }
  $o
}
function Leer-Todo {
  $medios = @{}; foreach ($d in (Get-PhysicalDisk)) { $medios["$($d.DeviceId)"] = "$($d.MediaType)" }
  if (Test-Path -LiteralPath $sctl) {
    $antes = @{}; foreach ($d in $script:discos) { $antes[$d.num] = $d }
    $script:discos = @(foreach ($k in ($medios.Keys | Sort-Object { [int]$_ })) { if ([int]$k -gt 25) { continue }; $x = Leer-Disco ([int]$k) $medios[$k]; if ($x) { $x } elseif ($antes[[int]$k]) { $antes[[int]$k] } })   # dormido: se queda lo último que se leyó
    $script:errorTxt = $(if ($medios.Count -and -not $script:discos.Count) { 'smartctl no ha podido leer los discos' } else { $null })
  }
  $mapa = @{}; foreach ($d in $script:discos) { $mapa["$($d.num)"] = @{ vida = $d.vida; horas = $d.horas; encendidos = $d.encendidos; escritoGB = $(if ($null -ne $d.escritoTB) { [math]::Round($d.escritoTB * 1000) } else { $null }); leidoGB = $(if ($null -ne $d.leidoTB) { [math]::Round($d.leidoTB * 1000) } else { $null }) } }
  $estado.smartctl = ConvertTo-Json -InputObject $mapa -Compress
  # última optimización de cada unidad, según el registro de Windows
  $opt = @{}
  foreach ($e in (Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'Microsoft-Windows-Defrag'; Id = 258 } -MaxEvents 80)) {
    $t = @($e.Properties | ForEach-Object { "$($_.Value)" }); if ("$($t[0])" -match 'an[aá]lisis|analysis') { continue }
    if (($t -join ' ') -match '\(([A-Z]:)\)' -and -not $opt[$Matches[1]]) { $opt[$Matches[1]] = Ms $e.TimeCreated }
  }
  $tw = Get-ScheduledTask -TaskPath '\Microsoft\Windows\Defrag\' -TaskName 'ScheduledDefrag'; $script:tareaWin = $(if ($tw) { "$($tw.State)" -ne 'Disabled' } else { $null })
  $nivel = @{}; try { foreach ($s in (ConvertFrom-Json $estado.smartJson).discos) { $nivel["$($s.num)"] = "$($s.nivel)" } } catch {}
  $script:unidades = @(foreach ($p in (Get-Partition | Where-Object { "$($_.DriveLetter)" -match '[A-Z]' } | Sort-Object DriveLetter)) {
      $l = "$($p.DriveLetter):"; $m = "$($medios["$($p.DiskNumber)"])"; if ($m -notin 'SSD', 'HDD') { $m = '?' }
      $di = New-Object IO.DriveInfo $l; if (-not $di.IsReady -or $di.DriveType -ne 'Fixed') { continue }
      $s = $script:discos | Where-Object { $_.num -eq $p.DiskNumber } | Select-Object -First 1; $mot = $null
      if (-not $estado.admin) { $mot = 'hace falta que el monitor se abra como administrador' }
      elseif ($m -eq '?') { $mot = 'no se sabe si es SSD o mecánico' }
      elseif ($m -eq 'HDD') {
        if ($nivel["$($p.DiskNumber)"] -eq 'mal' -or ($s -and $s.salud -eq $false)) { $mot = 'el disco tiene problemas de salud: copia lo importante y no lo fuerces' }
        elseif (-not $nivel["$($p.DiskNumber)"]) { $mot = 'todavía no se ha podido leer su salud' }
        elseif ($di.AvailableFreeSpace -lt 0.15 * $di.TotalSize) { $mot = 'necesita al menos un 15 % libre' }
      }
      [ordered]@{ letra = $l; disco = [int]$p.DiskNumber; medio = $m; optimizado = $opt[$l]; puede = (-not $mot); motivo = $mot; salud = $(if ($s -and $s.salud -eq $false) { 'mal' } else { $nivel["$($p.DiskNumber)"] }) } })
  $script:leidoT = Ms (Get-Date)
}
function Fin($ok, $texto) { $script:ultimo = [ordered]@{ t = Ms (Get-Date); ok = [bool]$ok; texto = $texto }; $script:ocupado = $null; Publicar }

function Medir-Velocidad($letra) {
  Leer-Todo; $u = $script:unidades | Where-Object { $_.letra -eq $letra } | Select-Object -First 1; if (-not $u) { Fin $false 'Unidad no válida'; return }
  if ($u.salud -eq 'mal') { Fin $false "No se mide $letra · el disco tiene problemas de salud: copia lo importante y no lo fuerces"; return }
  if (-not $u.salud) { Fin $false "No se mide $letra · todavía no se ha podido leer la salud de su disco. Prueba dentro de un minuto."; return }
  if (-not (Test-Path -LiteralPath $dspd)) { Fin $false 'Falta herramientas\diskspd.exe'; return }
  if ((New-Object IO.DriveInfo $letra).AvailableFreeSpace -lt 5GB) { Fin $false "$letra tiene menos de 5 GB libres: no se mide"; return }
  $dir = "$letra\pcmonitor-prueba-" + [guid]::NewGuid().ToString('N'); $f = "$dir\prueba.dat"; $r = @{}; $mal = $null
  $MB = $(if ($estado.discosMB) { [int]$estado.discosMB } else { 1024 })   # discosMB: solo para las pruebas automáticas
  try {
    if ([IO.Directory]::Exists($dir)) { throw 'la carpeta de prueba ya existe' }
    [IO.File]::WriteAllText($archTmp, $dir); $null = [IO.Directory]::CreateDirectory($dir)
    $pasos = @(@('seqEscribe', '-w100 -Z1M -b1M -o8 -W0 -d2', 'escritura seguida'), @('seqLee', '-w0 -b1M -o8 -W1 -d4', 'lectura seguida'), @('colaEscribe', '-w100 -Z1M -b4K -r4K -o32 -W0 -d2', 'escritura de trozos pequeños'),
      @('colaLee', '-w0 -b4K -r4K -o32 -W1 -d4', 'lectura de trozos pequeños'), @('unoEscribe', '-w100 -Z1M -b4K -r4K -o1 -W0 -d2', 'escritura uno a uno'), @('unoLee', '-w0 -b4K -r4K -o1 -W1 -d4', 'lectura uno a uno'))
    $k = 0
    foreach ($s in $pasos) {
      $script:ocupado.texto = "Midiendo $letra · $($s[2])"; $script:ocupado.pct = [int](100 * $k / $pasos.Count); Publicar; $k++
      $x = Esperar-A (Lanzar $dspd ("$(if ($k -eq 1) { "-c${MB}M " })$($s[1]) -t1 -Sh -L -Rxml `"$f`"")) 120
      if ($x.cancelado) { throw 'cancelado' }
      if ($x.codigo -ne 0) { throw "DiskSpd ha fallado (código $($x.codigo))" }
      try {
      $ts = ([xml]$x.texto).Results.TimeSpan; $b = 0.0; foreach ($t in $ts.Thread.Target) { $b += [double]$t.BytesCount }
      $seg = [double]::Parse($ts.TestTimeSeconds, [Globalization.CultureInfo]::InvariantCulture); $r[$s[0]] = [math]::Round($b / $seg / 1e6, 1)
      if ($s[0] -eq 'unoLee') { $r.unoLeeMs = [math]::Round([double]::Parse($ts.Latency.AverageReadMilliseconds, [Globalization.CultureInfo]::InvariantCulture), 3) }
      } catch { throw 'no se entiende la respuesta de DiskSpd' }
    }
  } catch { $mal = "$($_.Exception.Message)" } finally { Quitar-Prueba $dir }
  $queda = $(if ([IO.Directory]::Exists($dir)) { " Ha quedado la carpeta $dir, que puedes borrar." } else { '' })
  if ($mal) { Fin $false "Velocidad de $letra · $mal.$queda"; return }
  $velocidad[$letra] = [pscustomobject][ordered]@{ letra = $letra; t = Ms (Get-Date); seqLee = $r.seqLee; seqEscribe = $r.seqEscribe; colaLee = $r.colaLee; colaEscribe = $r.colaEscribe; unoLee = $r.unoLee; unoEscribe = $r.unoEscribe; unoLeeMs = $r.unoLeeMs }
  try { [IO.File]::WriteAllText("$archVel.tmp", (Json @($velocidad.Values))); Move-Item -LiteralPath "$archVel.tmp" $archVel -Force } catch {}
  Fin $true "Velocidad de $letra medida.$queda"
}
function Optimizar($letra) {
  Leer-Todo   # estado de salud recién leído antes de decidir
  $u = $script:unidades | Where-Object { $_.letra -eq $letra } | Select-Object -First 1
  if (-not $u -or -not $u.puede) { Fin $false "No se optimiza $letra · $($u.motivo)"; return }
  $arg = $(if ($u.medio -eq 'SSD') { "$letra /L" } elseif ($u.medio -eq 'HDD') { "$letra /O" } else { $null }); if (-not $arg) { Fin $false 'Tipo de disco desconocido'; return }
  $script:ocupado.texto = $(if ($u.medio -eq 'SSD') { "Enviando TRIM a $letra" } else { "Desfragmentando $letra (puede tardar horas; puedes seguir usando el PC)" }); Publicar
  $x = Esperar-A (Lanzar "$env:windir\System32\defrag.exe" $arg) 86400; $estado.discosCancelar = $false
  Leer-Todo
  if ($x.cancelado) {
    $sigue = "$((Get-Service defragsvc).Status)" -eq 'Running'
    Fin $false "Optimización de $letra cancelada. Los archivos están bien.$(if ($sigue) { ' Windows puede tardar un rato en parar del todo.' })"
  }
  elseif ($x.codigo -eq 0) { Fin $true "$letra optimizada." } else { Fin $false "Windows no ha podido optimizar $letra (código $($x.codigo))." }
}

Publicar
$ult = [datetime]::MinValue; $reintentos = 0
while ($estado.seguir) {
  $p = $null
  if ($estado.discosPedidos.TryDequeue([ref]$p)) {
    $estado.discosCancelar = $false
    try {
      switch ($p.tipo) {
        'leer' { Leer-Todo; Publicar }
        'test' {
          $d = $discos | Where-Object { $_.num -eq [int]$p.num } | Select-Object -First 1
          if ($d -and $d.puedeTest) {
            $r = Smartctl "-j -t short /dev/sd$([char](97 + [int]$d.num))"; Leer-Todo
            $ok = $r.codigo -ge 0 -and ($r.codigo -band 7) -eq 0   # bits 0-2: no se pudo abrir o dar la orden
            Fin $ok $(if ($ok) { "Prueba corta del disco $($d.num) en marcha (unos $($d.minutosTest) min)." } else { "El disco $($d.num) no ha aceptado la prueba." })
          }
        }
        { $_ -in 'velocidad', 'optimizar' } {
          if ($estado.juegoNombre) { Fin $false 'Hay una partida abierta: hazlo cuando cierres el juego.' }
          elseif ($estado.espObj -and (-not $estado.espObj.Terminado -or $estado.espObj.DupOcupado)) { Fin $false 'Espera a que termine el análisis de archivos.' }
          else {
            $ocupado = [ordered]@{ tipo = $p.tipo; letra = $p.letra; texto = 'Preparando…'; pct = $null; desde = Ms (Get-Date) }; Publicar
            if ($p.tipo -eq 'velocidad') { Medir-Velocidad $p.letra } else { Optimizar $p.letra }
          }
        }
      }
    } catch { Fin $false "Error: $($_.Exception.Message)" }
  }
  $estado.discosCancelar = $false   # un «cancelar» ya atendido no debe cortar la siguiente lectura
  $enTest = @($discos | Where-Object { $_.test.estado -eq 'en marcha' }).Count
  if (((Get-Date) - $ult).TotalSeconds -ge $(if ($enTest) { 15 } else { 1800 })) { try { Leer-Todo } catch { $errorTxt = "$_" }; $ult = Get-Date; Publicar; $estado.listos.Enqueue("discos") }
  # si al arrancar el SMART del monitor aún no estaba, se repite pronto (como mucho 3 veces, por si algún disco no lo da nunca)
  if ($reintentos -lt 3 -and ((Get-Date) - $ult).TotalSeconds -ge 15 -and @($unidades | Where-Object { -not $_.salud }).Count) { $reintentos++; $ult = [datetime]::MinValue }
  Start-Sleep -Milliseconds 400
}
