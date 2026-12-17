# Hilo de la sección Actualizaciones: versión de Windows, reinicio pendiente, Windows Update
# (pendientes, historial y las que se reinstalan en bucle), driver de NVIDIA frente al último
# publicado, drivers de terceros y dispositivos con error. Solo lee: no instala nada.
# Lo barato cada 10 min; Windows Update y NVIDIA cada 6 h o cuando la página lo pide.
param($estado, $raiz)
$ErrorActionPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = 'Tls12'
function Ms($fecha) { if ($fecha) { [int64](([datetime]$fecha).ToUniversalTime() - [datetime]'1970-01-01').TotalMilliseconds } }

# avisos ya dados (para no repetir): driver NVIDIA avisado, dispositivos avisados, día del último aviso de pendientes
$archVisto = Join-Path $raiz 'actualizaciones-visto.json'
$visto = @{ nvidia = ''; dispositivos = @(); pendientesDia = ''; reinicioDia = '' }
if (Test-Path $archVisto) { try { $j = ConvertFrom-Json ([IO.File]::ReadAllText($archVisto)); foreach ($k in 'nvidia', 'pendientesDia', 'reinicioDia') { if ($j.$k) { $visto[$k] = "$($j.$k)" } }; $visto.dispositivos = @($j.dispositivos) } catch {} }
function Guardar-Visto { try { [IO.File]::WriteAllText($archVisto, (ConvertTo-Json -InputObject $visto -Compress)) } catch {} }
function Avisar($k, $texto) { $estado.avisosExternos.Enqueue(@{ k = $k; texto = $texto }) }

$CODIGOS = @{ 1 = 'mal configurado'; 3 = 'el driver puede estar dañado'; 10 = 'no puede arrancar'; 12 = 'no hay recursos libres'; 14 = 'hay que reiniciar'
  18 = 'hay que reinstalar el driver'; 19 = 'registro dañado'; 21 = 'Windows lo está quitando'; 22 = 'desactivado'; 24 = 'no está presente o falta el driver'
  28 = 'no tiene driver instalado'; 31 = 'el driver no carga'; 32 = 'servicio desactivado'; 37 = 'el driver falló al iniciar'; 39 = 'driver dañado o que falta'
  43 = 'Windows lo detuvo porque informó de un fallo'; 45 = 'no está conectado'; 52 = 'driver sin firma válida' }

function Leer-Windows {
  $cv = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
  $reinicio = (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired') -or (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending')
  $arranque = (Get-CimInstance Win32_OperatingSystem).LastBootUpTime
  [ordered]@{ nombre = "$($cv.ProductName)"; version = "$($cv.DisplayVersion)"; build = "$($cv.CurrentBuild).$($cv.UBR)"; reinicio = [bool]$reinicio; arranque = Ms $arranque
    es10 = [int]$cv.CurrentBuild -lt 22000 }
}
function Leer-Dispositivos {
  @(Get-CimInstance Win32_PnPEntity -Filter 'ConfigManagerErrorCode <> 0' | Where-Object { $_.ConfigManagerErrorCode -ne 45 } | ForEach-Object {
      [ordered]@{ nombre = "$($_.Name)"; codigo = [int]$_.ConfigManagerErrorCode; significado = $(if ($CODIGOS[[int]$_.ConfigManagerErrorCode]) { $CODIGOS[[int]$_.ConfigManagerErrorCode] } else { 'error' }); id = "$($_.PNPDeviceID)" } })
}
function Leer-Drivers {
  # drivers de terceros (los genéricos de Microsoft no interesan), uno por dispositivo
  $vistos = @{}
  @(Get-CimInstance Win32_PnPSignedDriver -Property DeviceName, DriverVersion, DriverDate, DeviceClass, Manufacturer |
      Where-Object { $_.DeviceName -and $_.DriverVersion -and $_.Manufacturer -and $_.Manufacturer -notmatch '^(Microsoft|\(|Standard|Generic)' -and $_.DeviceClass -notin 'VOLUME', 'VOLUMESNAPSHOT', 'PRINTQUEUE', 'SOFTWARECOMPONENT', 'DISKDRIVE', 'MONITOR' } |
      Sort-Object DeviceClass, DeviceName | ForEach-Object {
        $k = "$($_.DeviceName)|$($_.DriverVersion)"; if ($vistos[$k]) { return }; $vistos[$k] = 1
        [ordered]@{ clase = "$($_.DeviceClass)"; nombre = "$($_.DeviceName)"; version = "$($_.DriverVersion)"; fecha = Ms $_.DriverDate; fabricante = "$($_.Manufacturer)" } })
}
function Leer-Programas {
  $u = Get-ItemProperty HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*, HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*
  $chip = $u | Where-Object { $_.DisplayName -match 'AMD Chipset Software' } | Select-Object -First 1
  [ordered]@{ amdChipset = $(if ($chip) { "$($chip.DisplayVersion)" } else { $null }) }
}
function Leer-WindowsUpdate {
  $r = [ordered]@{ t = Ms (Get-Date); pendientes = @(); historial = @(); repetidas = @(); ultimaKB = $null; error = $null }
  try {
    $s = New-Object -ComObject Microsoft.Update.Session
    $b = $s.CreateUpdateSearcher(); $b.Online = $true
    $res = $b.Search('IsInstalled=0 and IsHidden=0')
    $r.pendientes = @(foreach ($u in $res.Updates) {
        $cats = @($u.Categories | ForEach-Object { "$($_.Name)" })
        [ordered]@{ titulo = "$($u.Title)"; tipo = $(if ($cats -match 'Driver') { 'driver' } elseif ($cats -match 'Security|Seguridad|Critical|Crítica') { 'seguridad' } elseif ($cats -match 'Definition|Definici') { 'defender' } else { 'otra' })
          descargada = [bool]$u.IsDownloaded; mb = [math]::Round($u.MaxDownloadSize / 1MB); opcional = -not $u.AutoSelectOnWebSites } })
    $n = [math]::Min(300, $b.GetTotalHistoryCount())
    $h = @(foreach ($x in $b.QueryHistory(0, $n)) { if ($x.Title -and $x.Title -notmatch 'KB2267602|inteligencia de seguridad|Security Intelligence') { [ordered]@{ titulo = "$($x.Title)"; t = Ms $x.Date; ok = $x.ResultCode -eq 2; codigo = [int]$x.ResultCode } } })
    # historial sin repeticiones seguidas (una actualización en bucle taparía todo lo demás)
    $hist = New-Object System.Collections.Generic.List[object]
    foreach ($x in $h) { $u = $(if ($hist.Count) { $hist[$hist.Count - 1] }); if ($u -and $u.titulo -eq $x.titulo -and $u.ok -eq $x.ok) { $u.veces++ } else { $x.veces = 1; $hist.Add($x) }; if ($hist.Count -ge 15) { break } }
    $r.historial = $hist.ToArray()
    # la última actualización de Windows de verdad (con número KB), para saber si siguen llegando parches
    $r.ultimaKB = $h | Where-Object { $_.ok -and $_.titulo -match '\(KB\d+\)' } | Select-Object -First 1
    # la misma actualización instalada varias veces en 30 días = bucle (Windows la quita y la vuelve a poner)
    $limite = Ms (Get-Date).AddDays(-30)
    $r.repetidas = @($h | Where-Object { $_.t -ge $limite } | Group-Object { $_.titulo } | Where-Object { $_.Count -ge 3 } | ForEach-Object {
        [ordered]@{ titulo = $_.Name; veces = $_.Count; ultima = ($_.Group | ForEach-Object { $_.t } | Measure-Object -Maximum).Maximum } })
  } catch { $r.error = "$_" }
  $r
}
function Leer-Nvidia {
  $r = [ordered]@{ t = Ms (Get-Date); instalada = $null; gpu = $null; ultima = $null; fecha = $null; url = $null; nueva = $false; error = $null }
  try {
    $q = & nvidia-smi --query-gpu=name,driver_version --format=csv,noheader 2>$null | Select-Object -First 1
    if (-not $q) { $r.error = 'sin gráfica NVIDIA'; return $r }
    $p = $q -split ',\s*'; $r.gpu = $p[0].Trim(); $r.instalada = $p[1].Trim()
    # códigos de NVIDIA para el modelo de gráfica (lista oficial de productos)
    $prods = [xml](Invoke-WebRequest 'https://www.nvidia.com/Download/API/lookupValueSearch.aspx?TypeID=3' -UseBasicParsing -TimeoutSec 30).Content
    $nombre = $r.gpu -replace '^NVIDIA\s+', ''
    $prod = $prods.LookupValueSearch.LookupValues.LookupValue | Where-Object { $_.Name -eq $nombre -or $_.Name -eq "NVIDIA $nombre" } | Select-Object -First 1
    if (-not $prod) { $r.error = "NVIDIA no lista el modelo $nombre"; return $r }
    $u = "https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php?func=DriverManualLookup&psid=$($prod.ParentID)&pfid=$($prod.Value)&osID=57&languageCode=1033&isWHQL=1&dch=1&sort1=0&numberOfResults=1"
    $j = (Invoke-WebRequest $u -UseBasicParsing -TimeoutSec 30).Content | ConvertFrom-Json
    $i = @($j.IDS)[0].downloadInfo
    $r.ultima = "$($i.Version)"; $r.fecha = "$($i.ReleaseDateTime)"; $r.url = "$($i.DownloadURL)"
    $r.nueva = [version]$r.ultima -gt [version]$r.instalada
  } catch { $r.error = "$_" }
  $r
}

# mandos virtuales (Steam, Xbox, DS4Windows): sin driver es lo normal si no se usan
$VIRTUALES = 'Synthetic|Virtual|ViGEm|DS4' 
$wu = $null; $nv = $null; $ultLento = [datetime]::MinValue; $drivers = @(); $ultDrivers = [datetime]::MinValue
# lo último guardado en disco: Windows Update y NVIDIA (lentos) no se repiten si tienen menos de 6 h
$archCache = Join-Path $estado.cacheDir 'actualizaciones.json'
if (Test-Path $archCache) {
  try {
    $c = ConvertFrom-Json ([IO.File]::ReadAllText($archCache))
    if ($c.wu -and $c.nvidia -and $c.wu.t) { $wu = $c.wu; $nv = $c.nvidia; $ultLento = ([datetime]'1970-01-01').AddMilliseconds([int64]$c.wu.t).ToLocalTime() }
    if ($c.drivers) { $drivers = @($c.drivers) }
  } catch {}
}
while ($estado.seguir) {
  $t0 = Get-Date
  try {
    $estado.actOcupado = $true
    $win = Leer-Windows; $disp = @(Leer-Dispositivos); $prog = Leer-Programas
    if (($t0 - $ultDrivers).TotalMinutes -ge 60) { $drivers = @(Leer-Drivers); $ultDrivers = $t0 }
    if ($estado.actPedir -or ($t0 - $ultLento).TotalHours -ge 6) {
      $estado.actPedir = $false; $ultLento = $t0
      $wu = Leer-WindowsUpdate; $nv = Leer-Nvidia
    } elseif ($nv -and $nv.ultima) {
      # driver instalado al momento (si lo acabas de actualizar, no esperar 6 h a que lo vea)
      $q = & nvidia-smi --query-gpu=driver_version --format=csv,noheader 2>$null | Select-Object -First 1
      if ($q -and "$q".Trim() -ne "$($nv.instalada)") { $nv.instalada = "$q".Trim(); try { $nv.nueva = [version]$nv.ultima -gt [version]$nv.instalada } catch {} }
    }
    $estado.actJson = ConvertTo-Json -InputObject ([ordered]@{ t = Ms $t0; windows = $win; wu = $wu; nvidia = $nv; drivers = $drivers; dispositivos = $disp; programas = $prog }) -Depth 5 -Compress
    $estado.actT = Ms (Get-Date)
    try { [IO.File]::WriteAllText("$archCache.tmp", $estado.actJson); Move-Item "$archCache.tmp" $archCache -Force } catch {}
    # resumen para el menú: cuántas cosas piden atención
    $n = 0; if ($nv -and $nv.nueva) { $n++ }; if ($win.reinicio) { $n++ }; $n += @($disp | Where-Object { $_.codigo -ne 22 -and $_.nombre -notmatch $VIRTUALES }).Count
    if ($wu) { $n += @($wu.pendientes | Where-Object { $_.tipo -eq 'seguridad' }).Count }
    $estado.actPendientes = $n

    # avisos (cada cosa una vez)
    $hoy = $t0.ToString('yyyy-MM-dd'); $cambio = $false
    if ($nv -and $nv.nueva -and $visto.nvidia -ne $nv.ultima) { Avisar 'actNvidia' "Hay un driver nuevo de NVIDIA: $($nv.ultima) (tienes el $($nv.instalada))."; $visto.nvidia = $nv.ultima; $cambio = $true }
    foreach ($d in $disp) { if ($d.codigo -ne 22 -and $d.nombre -notmatch $VIRTUALES -and $visto.dispositivos -notcontains $d.id) { Avisar 'actDispositivo' "Dispositivo con problemas: $($d.nombre) ($($d.significado), código $($d.codigo))."; $visto.dispositivos += $d.id; $cambio = $true } }
    if ($wu -and @($wu.pendientes | Where-Object { $_.tipo -eq 'seguridad' }).Count -and $visto.pendientesDia -ne $hoy) { Avisar 'actWindows' "Windows tiene actualizaciones de seguridad pendientes."; $visto.pendientesDia = $hoy; $cambio = $true }
    if ($win.reinicio -and $visto.reinicioDia -ne $hoy) { Avisar 'actReinicio' "Windows necesita reiniciar para terminar de instalar actualizaciones."; $visto.reinicioDia = $hoy; $cambio = $true }
    if ($cambio) { Guardar-Visto }
  } catch { $estado.actError = "$_" }
  $estado.actOcupado = $false; $estado.listos.Enqueue("actualizaciones")
  for ($i = 0; $i -lt 600 -and $estado.seguir -and -not $estado.actPedir; $i++) { Start-Sleep 1 }
}
