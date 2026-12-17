# Salud de Windows (registro de eventos) y SMART de los discos.
param($estado, $raiz)
$ErrorActionPreference = 'SilentlyContinue'
. (Join-Path $estado.modulos 'smart.ps1')
# historial SMART diario: { 'AAAA-MM-DD': { '<disco>': { reasignados, pendientes, incorregibles, reportados, crc, vida, temp } } }
$archSmart = Join-Path $raiz 'discos-smart.json'
$smartDias = [ordered]@{}
if (Test-Path $archSmart) {
  try {
    $j = ConvertFrom-Json ([IO.File]::ReadAllText($archSmart))
    foreach ($p in $j.dias.PSObject.Properties) { $smartDias[$p.Name] = @{}; foreach ($q in $p.Value.PSObject.Properties) { $h = @{}; foreach ($r in $q.Value.PSObject.Properties) { $h[$r.Name] = $r.Value }; $smartDias[$p.Name][$q.Name] = $h } }
  } catch {}
}
$CAMPOS_SMART = 'reasignados', 'pendientes', 'incorregibles', 'reportados', 'crc', 'defectuosos'
function Revisar-Smart {
  $lista = Leer-Smart
  $hoy = (Get-Date).ToString('yyyy-MM-dd')
  # lo último conocido de cada disco, de días anteriores, para ver si algo ha subido
  $antes = @{}
  foreach ($dia in @($smartDias.Keys | Where-Object { $_ -lt $hoy } | Sort-Object)) { foreach ($n in $smartDias[$dia].Keys) { $antes[$n] = $smartDias[$dia][$n] } }
  if ($smartDias.Contains($hoy)) { foreach ($n in $smartDias[$hoy].Keys) { $antes[$n] = $smartDias[$hoy][$n] } } else { $smartDias[$hoy] = @{} }
  $vidas = @{}; foreach ($s in @($estado.saludDiscos)) { if ($s -and $null -ne $s.vida) { $vidas["$($s.num)"] = $s.vida } }
  $peor = 'ok'
  foreach ($s in $lista) {
    $n = "$($s.num)"
    $s.nivel = Nivel-Smart $s
    if ($vidas.ContainsKey($n)) { $s.vida = $vidas[$n] }
    if ($s.nivel -eq 'mal' -or ($s.nivel -eq 'aviso' -and $peor -eq 'ok')) { $peor = $s.nivel }
    $foto = @{}; foreach ($c in $CAMPOS_SMART) { if ($null -ne $s[$c]) { $foto[$c] = $s[$c] } }
    if ($null -ne $s.vida) { $foto.vida = $s.vida }; if ($null -ne $s.temp) { $foto.temp = $s.temp }
    # avisos: un contador grave que sube, o el disco que predice su propio fallo
    $a = $antes[$n]
    if ($a) {
      $subidas = @(foreach ($c in $CAMPOS_SMART) { if ($null -ne $foto[$c] -and $null -ne $a[$c] -and [double]$foto[$c] -gt [double]$a[$c]) { "$(@{ reasignados = 'sectores reasignados'; pendientes = 'sectores pendientes'; incorregibles = 'sectores incorregibles'; reportados = 'errores sin corregir'; crc = 'errores de cable'; defectuosos = 'bloques defectuosos' }[$c]) +$([double]$foto[$c] - [double]$a[$c])" } })
      if ($subidas.Count) { $estado.avisosExternos.Enqueue(@{ k = "smart-$n"; texto = "Disco $n ($($s.modelo)): han subido $($subidas -join ', '). Haz copia de seguridad de lo que tenga." }) }
      if ($null -ne $foto.vida -and $null -ne $a.vida -and [math]::Floor([double]$foto.vida / 10) -lt [math]::Floor([double]$a.vida / 10)) { $estado.avisosExternos.Enqueue(@{ k = "smartVida-$n"; texto = "Disco $n ($($s.modelo)): la vida restante baja al $($foto.vida) %." }) }
    }
    if ($s.predice) { $estado.avisosExternos.Enqueue(@{ k = "smartPredice-$n"; texto = "Disco $n ($($s.modelo)): el propio disco avisa de que va a fallar. Copia de seguridad YA." }) }
    $smartDias[$hoy][$n] = $foto
    # historia de los últimos 365 días para la página
    $s.historia = @(foreach ($dia in $smartDias.Keys) { $x = $smartDias[$dia][$n]; if ($x) { $o = [ordered]@{ d = $dia }; foreach ($k in $x.Keys) { $o[$k] = $x[$k] }; $o } })
  }
  while ($smartDias.Count -gt 365) { $smartDias.RemoveAt(0) }
  try { $tmp = "$archSmart.tmp"; [IO.File]::WriteAllText($tmp, (ConvertTo-Json -InputObject ([ordered]@{ nota = 'contadores SMART por disco y día'; dias = $smartDias }) -Depth 5 -Compress)); Move-Item $tmp $archSmart -Force } catch {}
  $estado.smartJson = ConvertTo-Json -InputObject ([ordered]@{ t = Ms (Get-Date); nivel = $peor; discos = $lista }) -Depth 6 -Compress
  $estado.smartNivel = $peor; $estado.smartT = Ms (Get-Date); try { $cf = Join-Path $estado.cacheDir 'smart.json'; [IO.File]::WriteAllText("$cf.tmp", $estado.smartJson); Move-Item "$cf.tmp" $cf -Force } catch {}
}
function Ms($fecha) { [int64](($fecha.ToUniversalTime() - [datetime]'1970-01-01').TotalMilliseconds) }
function Linea($e) { $m = "$($e.Message)"; if ($m) { ($m -split "`n")[0].Trim() } else { "suceso $($e.Id) de $($e.ProviderName)" } }
function Disco($texto) {
  # \Device\Harddisk1\DR1 o "del disco 0" -> número y modelo
  if ($texto -match 'Harddisk(\d+)|disco (\d+)') { $n = $(if ($Matches[1]) { $Matches[1] } else { $Matches[2] }); $m = $estado.discoNombre[$n]; return "disco $n$(if ($m) { " ($m)" })" }
  $null
}
$PANTALLAZOS = @{
  0x0A = 'IRQL_NOT_LESS_OR_EQUAL|un driver accedió a memoria que no debía'; 0x1A = 'MEMORY_MANAGEMENT|suele ser la RAM (o su perfil EXPO/XMP)'
  0x1E = 'KMODE_EXCEPTION_NOT_HANDLED|fallo de un driver'; 0x3B = 'SYSTEM_SERVICE_EXCEPTION|fallo de un driver o de un archivo de sistema'
  0x50 = 'PAGE_FAULT_IN_NONPAGED_AREA|RAM o driver'; 0x7E = 'SYSTEM_THREAD_EXCEPTION_NOT_HANDLED|fallo de un driver'
  0x7F = 'UNEXPECTED_KERNEL_MODE_TRAP|hardware (RAM, CPU) u overclock'; 0x9F = 'DRIVER_POWER_STATE_FAILURE|un driver al suspender o despertar'
  0xBE = 'ATTEMPTED_WRITE_TO_READONLY_MEMORY|casi siempre un driver'; 0xC2 = 'BAD_POOL_CALLER|fallo de un driver'
  0xD1 = 'DRIVER_IRQL_NOT_LESS_OR_EQUAL|fallo de un driver (a menudo red o gráfica)'; 0xEF = 'CRITICAL_PROCESS_DIED|un proceso de Windows murió: disco o archivos de sistema'
  0x101 = 'CLOCK_WATCHDOG_TIMEOUT|CPU inestable (overclock, voltaje, PBO)'; 0x116 = 'VIDEO_TDR_FAILURE|el driver de la gráfica'
  0x117 = 'VIDEO_TDR_TIMEOUT_DETECTED|el driver de la gráfica'; 0x124 = 'WHEA_UNCORRECTABLE_ERROR|error de hardware: CPU, RAM o overclock'
  0x133 = 'DPC_WATCHDOG_VIOLATION|un driver o el firmware de un SSD'; 0x139 = 'KERNEL_SECURITY_CHECK_FAILURE|driver o RAM'
  0x19 = 'BAD_POOL_HEADER|driver o RAM'; 0x109 = 'CRITICAL_STRUCTURE_CORRUPTION|RAM o un driver'; 0x7A = 'KERNEL_DATA_INPAGE_ERROR|no se pudo leer del disco: disco o cable'
  0x24 = 'NTFS_FILE_SYSTEM|problema del disco o del sistema de archivos'; 0x154 = 'UNEXPECTED_STORE_EXCEPTION|disco o su driver'
}
$archVisto = Join-Path $raiz 'sucesos-visto.txt'
$visto = Get-Date
if (Test-Path $archVisto) { try { $visto = [datetime]::FromBinary([int64]([IO.File]::ReadAllText($archVisto).Trim())) } catch {} }
$primera = $true
# espera a la lista de discos (datos fijos) para poner el modelo en los errores de disco
for ($i = 0; $i -lt 60 -and -not $estado.discoNombre.Count; $i++) { Start-Sleep -Milliseconds 200 }
while ($estado.seguir) {
  $desde = (Get-Date).AddDays(-30)
  $lista = New-Object System.Collections.Generic.List[object]
  function Suceso($e, $cat, $titulo, $detalle, $grave, $consejo) { $lista.Add([ordered]@{ t = Ms $e.TimeCreated; cat = $cat; titulo = $titulo; detalle = $detalle; grave = $grave; consejo = $consejo; id = $e.Id; fuente = $e.ProviderName; fecha = $e.TimeCreated }) }
  # Pantallazos azules
  foreach ($e in @(Get-WinEvent -FilterHashtable @{ LogName = 'System'; ProviderName = 'Microsoft-Windows-WER-SystemErrorReporting'; Id = 1001; StartTime = $desde })) {
    $txt = "$($e.Properties[0].Value)"; $cod = $null; if ($txt -match '0x([0-9a-fA-F]+)') { $cod = [Convert]::ToInt64($Matches[1], 16) }
    $info = $(if ($null -ne $cod -and $PANTALLAZOS.ContainsKey([int]$cod)) { $PANTALLAZOS[[int]$cod] -split '\|' } else { @('', '') })
    $nombre = $(if ($null -ne $cod) { '0x{0:X}' -f $cod } else { '?' }) + $(if ($info[0]) { " $($info[0])" })
    Suceso $e 'pantallazo' "Pantallazo azul: $nombre" "volcado: $([IO.Path]::GetFileName("$($e.Properties[1].Value)"))" $true $(if ($info[1]) { "Causa habitual: $($info[1])." } else { '' })
  }
  # Apagados de golpe (sin pantallazo: los que tienen pantallazo ya salen arriba)
  foreach ($e in @(Get-WinEvent -FilterHashtable @{ LogName = 'System'; ProviderName = 'Microsoft-Windows-Kernel-Power'; Id = 41; StartTime = $desde })) {
    $x = @{}; foreach ($n in ([xml]$e.ToXml()).Event.EventData.Data) { $x[$n.Name] = $n.'#text' }
    if ([int64]$x['BugcheckCode'] -ne 0) { continue }
    if ([int64]$x['PowerButtonTimestamp'] -ne 0) { Suceso $e 'apagon' 'Apagado con el botón' 'se mantuvo pulsado el botón de encendido (¿estaba colgado?)' $true 'Si fue porque se colgó, mira si coincide con temperaturas altas o con un juego.' }
    else { Suceso $e 'apagon' 'Apagado de golpe' 'el PC se apagó o reinició sin cerrar Windows' $true 'Corte de luz, botón de reinicio o la fuente de alimentación. Si se repite jugando, sospecha de la fuente o de la temperatura.' }
  }
  # Errores de hardware (WHEA)
  foreach ($e in @(Get-WinEvent -FilterHashtable @{ LogName = 'System'; ProviderName = 'Microsoft-Windows-WHEA-Logger'; StartTime = $desde })) {
    $fatal = $e.Id -in 1, 18, 20, 46 -or $e.Level -le 2
    Suceso $e 'hardware' $(if ($fatal) { 'Error de hardware grave' } else { 'Error de hardware corregido' }) (Linea $e) $true 'Suelen delatar un overclock, un perfil EXPO/XMP de la RAM o un componente inestable.'
  }
  # Gráfica
  foreach ($e in @(Get-WinEvent -FilterHashtable @{ LogName = 'System'; ProviderName = 'Display', 'nvlddmkm'; Level = 1, 2, 3; StartTime = $desde })) {
    $t = $(if ($e.ProviderName -eq 'Display') { 'El driver de la gráfica se colgó y se recuperó' } else { "Error del driver de NVIDIA (suceso $($e.Id))" })
    Suceso $e 'grafica' $t (Linea $e) $true 'Si se repite: reinstala el driver de NVIDIA (limpio) y revisa la temperatura y el overclock de la gráfica.'
  }
  # Discos
  foreach ($e in @(Get-WinEvent -FilterHashtable @{ LogName = 'System'; ProviderName = 'disk', 'Ntfs', 'stornvme', 'storahci'; Level = 1, 2, 3; StartTime = $desde })) {
    $l = Linea $e; $dk = Disco $l
    $t = switch ("$($e.ProviderName)/$($e.Id)") {
      'disk/7' { "Sectores dañados en el $dk" } 'disk/11' { "Error de la controladora del $dk" } 'disk/51' { "Error al paginar en el $dk" }
      'disk/153' { "Lectura o escritura reintentada en el $dk" } 'disk/154' { "Error de hardware en el $dk" }
      { $_ -like 'Ntfs/*' } { 'El sistema de archivos tiene errores' } { $_ -like 'stor*/129' } { 'La controladora de discos se reinició' }
      default { "Error de disco ($($e.ProviderName) $($e.Id))" }
    }
    $grave = "$($e.ProviderName)/$($e.Id)" -in 'disk/7', 'disk/11', 'disk/51', 'disk/154' -or $e.ProviderName -eq 'Ntfs'
    Suceso $e 'disco' ($t -replace ' el $', '') $l $grave $(if ("$($e.ProviderName)/$($e.Id)" -eq 'disk/7') { 'Haz copia de lo importante de ese disco: los sectores dañados suelen ir a más.' } else { 'Revisa el cable SATA y la salud SMART del disco.' })
  }
  # Programas cerrados de golpe (agrupados por programa)
  $programas = @{}
  foreach ($e in @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'Application Error', 'Application Hang'; StartTime = $desde })) {
    $app = "$($e.Properties[0].Value)" -replace '\.exe$', ''
    if (-not $programas.ContainsKey($app)) { $programas[$app] = [ordered]@{ programa = $app; veces = 0; colgados = 0; ultimo = 0; modulo = '' } }
    $p = $programas[$app]; if ($e.Id -eq 1002) { $p.colgados++ } else { $p.veces++ }
    if ((Ms $e.TimeCreated) -gt $p.ultimo) { $p.ultimo = Ms $e.TimeCreated; if ($e.Id -eq 1000) { $p.modulo = "$($e.Properties[3].Value)" } }
  }
  # Arranques y volcados
  $arranques = @(Get-WinEvent -FilterHashtable @{ LogName = 'System'; Id = 6005; StartTime = $desde })
  $volcados = @(Get-ChildItem "$env:windir\Minidump" -Filter *.dmp | Sort-Object LastWriteTime -Descending | Select-Object -First 10 | ForEach-Object { [ordered]@{ nombre = $_.Name; t = Ms $_.LastWriteTime; kb = [int]($_.Length / 1KB) } })

  $orden = @($lista | Sort-Object { $_.t } -Descending)
  $hace7 = Ms ((Get-Date).AddDays(-7))
  $cuenta = { param($c, [switch]$graves) @($orden | Where-Object { $_.cat -eq $c -and (-not $graves -or $_.grave) }).Count }
  $recientes = @($orden | Where-Object { $_.grave -and $_.t -ge $hace7 }).Count
  $nivel = $(if ($recientes) { 'mal' } elseif (@($orden | Where-Object { $_.grave }).Count) { 'aviso' } else { 'ok' })
  $res = [ordered]@{
    t = Ms (Get-Date); dias = 30; nivel = $nivel
    cuentas = [ordered]@{ pantallazo = & $cuenta 'pantallazo'; apagon = & $cuenta 'apagon'; hardware = & $cuenta 'hardware'; grafica = & $cuenta 'grafica'; disco = & $cuenta 'disco' -graves; discoLeve = (& $cuenta 'disco') - (& $cuenta 'disco' -graves); programas = @($programas.Values | ForEach-Object { $_.veces + $_.colgados } | Measure-Object -Sum).Sum }
    arranques = $arranques.Count; ultimoArranque = $(if ($arranques) { Ms $arranques[0].TimeCreated } else { $null })
    sucesos = @($orden | Select-Object -First 200 | ForEach-Object { $o = [ordered]@{}; foreach ($k in 't', 'cat', 'titulo', 'detalle', 'grave', 'consejo', 'id', 'fuente') { $o[$k] = $_[$k] }; $o })
    programas = @($programas.Values | Sort-Object { $_.veces + $_.colgados } -Descending)
    volcados = $volcados
  }
  $estado.sucesosJson = $res | ConvertTo-Json -Depth 5 -Compress
  $estado.sucesosNivel = $nivel; $estado.sucesosT = $res.t; try { $cf = Join-Path $estado.cacheDir 'sucesos.json'; [IO.File]::WriteAllText("$cf.tmp", $estado.sucesosJson); Move-Item "$cf.tmp" $cf -Force } catch {}
  $estado.sucesosResumen = "$(@($orden | Where-Object { $_.grave }).Count) graves en 30 días"

  # Sucesos graves nuevos -> avisos del monitor (agrupados por tipo para no llenar la lista)
  $nuevos = @($orden | Where-Object { $_.grave -and $_.fecha -gt $visto })
  if (-not $primera -or (Test-Path $archVisto)) {
    foreach ($g in $nuevos | Group-Object { $_.cat }) {
      $e = $g.Group[0]
      $txt = "$($e.titulo) ($($e.fecha.ToString('dd/MM HH:mm'))$(if ($g.Count -gt 1) { " y $($g.Count - 1) más" }))"
      $estado.avisosExternos.Enqueue(@{ k = "windows-$($g.Name)"; texto = "Windows: $txt" })
    }
  }
  $visto = Get-Date; $primera = $false
  try { [IO.File]::WriteAllText($archVisto, "$($visto.ToBinary())") } catch {}

  try { Revisar-Smart } catch { $estado.smartError = "$_" }
  $estado.listos.Enqueue("sucesos")
  for ($i = 0; $i -lt 600 -and $estado.seguir -and -not $estado.sucesosPedir; $i++) { Start-Sleep 1 }
  $estado.sucesosPedir = $false
}
