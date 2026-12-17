# Hilo de la sección Optimización: comprueba lo que más rendimiento da en juegos (RAM a su velocidad y en
# doble canal, Resizable BAR, enlace PCIe, hercios de las pantallas, modo de juego, HAGS, grabación de Xbox,
# integridad de memoria, gráfica de Java, TRIM, espacio libre, plan de energía) y la memoria de cada
# instalación de Minecraft. Solo cambia algo cuando la página lo pide (botón que pulsa el usuario), y cada
# cambio se apunta en optimizacion-ajustes.json con el valor de antes para poder deshacerlo.
# Comprueba al arrancar, cada 10 min y cuando la página lo pide.
param($estado, $raiz)
$ErrorActionPreference = 'SilentlyContinue'
function Ms($fecha) { if ($fecha) { [int64](([datetime]$fecha).ToUniversalTime() - [datetime]'1970-01-01').TotalMilliseconds } }

# ---- cambios hechos desde la página (para deshacer) y carpetas de Prism vistas ----
$archAjustes = Join-Path $raiz 'optimizacion-ajustes.json'
$ajustes = @{ cambios = New-Object System.Collections.ArrayList; prism = New-Object System.Collections.ArrayList }
if (Test-Path $archAjustes) {
  try {
    $j = ConvertFrom-Json ([IO.File]::ReadAllText($archAjustes))
    foreach ($c in @($j.cambios)) { if ($c) { [void]$ajustes.cambios.Add($c) } }
    foreach ($p in @($j.prism)) { if ($p) { [void]$ajustes.prism.Add("$p") } }
  } catch {}
}
function Guardar-Ajustes {
  try { [IO.File]::WriteAllText("$archAjustes.tmp", (ConvertTo-Json -InputObject $ajustes -Depth 6 -Compress)); Move-Item "$archAjustes.tmp" $archAjustes -Force } catch {}
}
function Anotar($id, $texto, $antes, [bool]$reinicio) {
  [void]$ajustes.cambios.Add([ordered]@{ t = Ms (Get-Date); id = $id; texto = $texto; antes = $antes; deshecho = $false; reinicio = $reinicio })
  while ($ajustes.cambios.Count -gt 50) { $ajustes.cambios.RemoveAt(0) }
  Guardar-Ajustes
}

function Leer-Reg($ruta, $nombre) { $p = Get-ItemProperty -Path $ruta -Name $nombre -ErrorAction SilentlyContinue; if ($p) { $p.$nombre } else { $null } }
function Poner-Reg($ruta, $nombre, $valor, $tipo = 'DWord') {
  if ($null -eq $valor) { Remove-ItemProperty -Path $ruta -Name $nombre -ErrorAction SilentlyContinue; return }
  if (-not (Test-Path $ruta)) { New-Item -Path $ruta -Force | Out-Null }
  Set-ItemProperty -Path $ruta -Name $nombre -Value $valor -Type $tipo -ErrorAction Stop
}
$R_JUEGO = 'HKCU:\Software\Microsoft\GameBar'
$R_HAGS = 'HKLM:\SYSTEM\CurrentControlSet\Control\GraphicsDrivers'
$R_DVR = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\GameDVR'
$R_DVR2 = 'HKCU:\System\GameConfigStore'
$R_GPU = 'HKCU:\Software\Microsoft\DirectX\UserGpuPreferences'
$AHORRO = 'a1841308-3541-4fab-bc81-f71556f20b4a'
$ABRIR = @{ pantalla = 'ms-settings:display'; graficos = 'ms-settings:display-advancedgraphics'; juego = 'ms-settings:gaming-gamemode'; captura = 'ms-settings:gaming-gamedvr' }

function Item($id, $grupo, $titulo, $nivel, $valor, $detalle, $como, $accion) {
  [ordered]@{ id = $id; grupo = $grupo; titulo = $titulo; nivel = $nivel; valor = $valor; detalle = $detalle; como = $como; accion = $accion }
}
function Boton($tipo, $texto, $id) { [ordered]@{ tipo = $tipo; texto = $texto; id = $id } }

# El consumo de cada programa, las partidas, las fugas de memoria y los arranques los mide el monitor (Uso.cs) y llegan en $estado.medOpt
function Med($k) { $m = $estado.medOpt; if ($m) { $m[$k] } }
function Leer-Arranques { [ordered]@{ arranques = @(Med 'arranques'); midiendo = [bool](Med 'midiendo') } }

# ---- Minecraft: dónde está Java y cuánta memoria tiene cada instalación ----
function Carpetas-Prism {
  $l = New-Object System.Collections.ArrayList
  foreach ($p in @($ajustes.prism) + @("$env:APPDATA\PrismLauncher")) { if ($p -and (Test-Path (Join-Path $p 'instances')) -and -not ($l -contains $p)) { [void]$l.Add($p) } }
  # Prism portátil: se aprende su carpeta cuando está abierto
  foreach ($pr in @(Get-Process prismlauncher -ErrorAction SilentlyContinue)) {
    $d = Split-Path "$($pr.Path)" -Parent
    if ($d -and (Test-Path (Join-Path $d 'instances')) -and -not ($l -contains $d)) { [void]$l.Add($d); if (-not ($ajustes.prism -contains $d)) { [void]$ajustes.prism.Add($d); Guardar-Ajustes } }
  }
  $l.ToArray()
}
function Leer-Cfg($archivo) {
  $h = @{}; foreach ($linea in [IO.File]::ReadAllLines($archivo)) { if ($linea -match '^([A-Za-z]+)=(.*)$') { $h[$Matches[1]] = $Matches[2] } }; $h
}
function Contar-Mods($carpeta) { if (Test-Path $carpeta) { @(Get-ChildItem -Path $carpeta -Filter *.jar -File -ErrorAction SilentlyContinue).Count } else { 0 } }
function Leer-Minecraft {
  $filas = New-Object System.Collections.ArrayList; $javas = New-Object System.Collections.ArrayList
  foreach ($raizP in Carpetas-Prism) {
    $glob = @{}; $cfg = Join-Path $raizP 'prismlauncher.cfg'; if (Test-Path $cfg) { $glob = Leer-Cfg $cfg }
    $maxGlobal = 4096; if ($glob.MaxMemAlloc) { $maxGlobal = [int]$glob.MaxMemAlloc }
    if ($glob.JavaPath) { [void]$javas.Add($glob.JavaPath) }
    foreach ($jv in @(Get-ChildItem -Path (Join-Path $raizP 'java\*\bin\javaw.exe') -ErrorAction SilentlyContinue)) { [void]$javas.Add($jv.FullName) }
    foreach ($ins in @(Get-ChildItem -Path (Join-Path $raizP 'instances') -Directory -ErrorAction SilentlyContinue)) {
      $ic = Join-Path $ins.FullName 'instance.cfg'; if (-not (Test-Path $ic)) { continue }
      $c = Leer-Cfg $ic
      $propia = $c.OverrideMemory -eq 'true' -and $c.MaxMemAlloc
      $mb = $maxGlobal; if ($propia) { $mb = [int]$c.MaxMemAlloc }
      if ($c.OverrideJavaLocation -eq 'true' -and $c.JavaPath) { [void]$javas.Add($c.JavaPath) }
      $mods = Contar-Mods (Join-Path $ins.FullName 'minecraft\mods'); if (-not $mods) { $mods = Contar-Mods (Join-Path $ins.FullName '.minecraft\mods') }
      $ult = $null; if ($c.lastLaunchTime) { $ult = [int64]$c.lastLaunchTime }
      $jugado = 0; if ($c.totalTimePlayed) { $jugado = [int64]$c.totalTimePlayed }
      $nombre = "$($c.name)"; if (-not $nombre) { $nombre = $ins.Name }
      [void]$filas.Add([ordered]@{ lanzador = 'Prism'; nombre = $nombre; carpeta = $ins.Name; mb = $mb; propia = [bool]$propia; mods = $mods; ultima = $ult; jugadoS = $jugado })
    }
  }
  # launcher oficial
  $mc = Join-Path $env:APPDATA '.minecraft'; $lp = Join-Path $mc 'launcher_profiles.json'
  if (Test-Path $lp) {
    try {
      $j = ConvertFrom-Json ([IO.File]::ReadAllText($lp))
      $modsOficial = Contar-Mods (Join-Path $mc 'mods')
      foreach ($pp in @($j.profiles.PSObject.Properties)) {
        $p = $pp.Value; $args2 = "$($p.javaArgs)"; $mb = 2048; $propia = $false
        if ($args2 -match '-Xmx(\d+)([GgMm])') { $mb = [int]$Matches[1]; if ($Matches[2] -in 'G', 'g') { $mb *= 1024 }; $propia = $true }
        if ($p.javaDir) { [void]$javas.Add(("$($p.javaDir)" -replace 'java\.exe$', 'javaw.exe')) }
        $nombre = "$($p.name)"
        if (-not $nombre) { if ($p.type -eq 'latest-release') { $nombre = 'Última versión' } elseif ($p.type -eq 'latest-snapshot') { $nombre = 'Última snapshot' } else { $nombre = "$($p.lastVersionId)" } }
        $ult = $null; if ($p.lastUsed) { $ult = Ms $p.lastUsed }
        $mods = 0; if ("$($p.lastVersionId)" -match 'fabric|forge|quilt') { $mods = $modsOficial }
        [void]$filas.Add([ordered]@{ lanzador = 'Oficial'; nombre = $nombre; carpeta = "$($p.lastVersionId)"; mb = $mb; propia = $propia; mods = $mods; ultima = $ult; jugadoS = 0 })
      }
    } catch {}
  }
  # Java que descarga el launcher oficial (instalado normal o desde la Microsoft Store)
  foreach ($rt in (Join-Path $mc 'runtime'), "$env:LOCALAPPDATA\Packages\Microsoft.4297127D64EC6_8wekyb3d8bbwe\LocalCache\Local\runtime") {
    foreach ($jv in @(Get-ChildItem -Path (Join-Path $rt '*\windows-x64\*\bin\javaw.exe') -ErrorAction SilentlyContinue)) { [void]$javas.Add($jv.FullName) }
  }
  foreach ($pr in @(Get-Process javaw -ErrorAction SilentlyContinue)) { if ($pr.Path) { [void]$javas.Add($pr.Path) } }
  # rutas únicas que existen (las de Prism vienen con /)
  $vistos = @{}; $lista = New-Object System.Collections.ArrayList
  foreach ($r in $javas) { $r2 = "$r" -replace '/', '\'; if ($r2 -and -not $vistos[$r2.ToLower()] -and (Test-Path -LiteralPath $r2)) { $vistos[$r2.ToLower()] = 1; [void]$lista.Add($r2) } }
  @{ filas = $filas.ToArray(); javas = $lista.ToArray() }
}
function Java-SinGrafica($javas) {
  $pref = Get-ItemProperty -Path $R_GPU -ErrorAction SilentlyContinue
  $nombres = @{}; if ($pref) { foreach ($p in $pref.PSObject.Properties) { $nombres[$p.Name.ToLower()] = "$($p.Value)" } }
  @($javas | Where-Object { "$($nombres[$_.ToLower()])" -notmatch 'GpuPreference=2' })
}

# ---- comprobaciones ----
function Comprobar {
  $items = New-Object System.Collections.ArrayList
  $arranque = Ms (Get-CimInstance Win32_OperatingSystem).LastBootUpTime
  $cpu = Get-CimInstance Win32_Processor | Select-Object -First 1
  $esAmd = "$($cpu.Manufacturer)" -match 'AMD'
  $perfil = 'XMP'; if ($esAmd) { $perfil = 'EXPO (o XMP)' }

  # RAM: velocidad y canales
  $mods = @(Get-CimInstance Win32_PhysicalMemory)
  if ($mods.Count) {
    $conf = [int](($mods | Measure-Object ConfiguredClockSpeed -Minimum).Minimum)
    $ddr = ''; if ($mods[0].SMBIOSMemoryType -eq 34) { $ddr = 'DDR5' } elseif ($mods[0].SMBIOSMemoryType -eq 26) { $ddr = 'DDR4' }
    $nominal = 0; $modelo = "$($mods[0].PartNumber)".Trim()
    foreach ($m in $mods) {
      $pn = "$($m.PartNumber)".Trim()
      if ($pn -match '(?<!\d)([2-8]\d00)(?!\d)') { $nominal = [int]$Matches[1] } elseif ($pn -match '^KF[45](\d{2})C') { $nominal = [int]$Matches[1] * 100 }
    }
    $gb = [math]::Round((($mods | Measure-Object Capacity -Sum).Sum) / 1GB)
    $valor = "$conf MT/s · $gb GB $ddr"
    if ($nominal -and $conf -lt $nominal - 100) {
      [void]$items.Add((Item 'ramVelocidad' 'hardware' 'Velocidad de la RAM' 'mal' $valor "Tu RAM ($modelo) es de $nominal MT/s, pero va a $conf. Estás perdiendo rendimiento en los juegos que dependen del procesador, como Minecraft." "Entra en la BIOS y activa el perfil $perfil. Se hace una vez y no hay que tocar nada más." $null))
    } elseif (-not $nominal -and (($ddr -eq 'DDR5' -and $conf -le 4800) -or ($ddr -eq 'DDR4' -and $conf -le 2666))) {
      [void]$items.Add((Item 'ramVelocidad' 'hardware' 'Velocidad de la RAM' 'mejorable' $valor "Va a la velocidad básica de $ddr. Si tu RAM es más rápida (mira la etiqueta o la caja), no la estás aprovechando." "Si es más rápida: BIOS → activa el perfil $perfil." $null))
    } else {
      $det = 'Va a la velocidad para la que está hecha.'; if ($nominal) { $det = "Va a $conf MT/s, la velocidad de su perfil ($modelo): el $perfil está activado." }
      [void]$items.Add((Item 'ramVelocidad' 'hardware' 'Velocidad de la RAM' 'ok' $valor $det '' $null))
    }
    $canales = @($mods | ForEach-Object { $t = "$($_.BankLabel) $($_.DeviceLocator)"; if ($t -match 'CHANNEL\s*([A-Z])\b') { $Matches[1] } elseif ($t -match '\bCH(?:ANNEL)?[\s_-]*([A-Z])\b') { $Matches[1] } } | Select-Object -Unique)
    if ($mods.Count -eq 1) {
      [void]$items.Add((Item 'ramCanales' 'hardware' 'Doble canal' 'mal' '1 módulo' 'Con un solo módulo la RAM trabaja en un solo canal: la mitad de ancho de banda. En juegos se nota bastante.' 'Añade un segundo módulo igual (o cambia a un kit de dos).' $null))
    } elseif ($canales.Count -eq 1) {
      [void]$items.Add((Item 'ramCanales' 'hardware' 'Doble canal' 'mal' "$($mods.Count) módulos en el canal $($canales[0])" 'Los módulos están en ranuras del mismo canal, así que la RAM va en un solo canal.' 'Ponlos en las ranuras que indica el manual de la placa (normalmente la 2.ª y la 4.ª empezando por el procesador: A2 y B2).' $null))
    } else {
      $v = "$($mods.Count) módulos"; if ($canales.Count -ge 2) { $v += " · canales $($canales -join ' y ')" }
      [void]$items.Add((Item 'ramCanales' 'hardware' 'Doble canal' 'ok' $v 'La RAM trabaja en doble canal.' '' $null))
    }
  }

  # gráfica NVIDIA: Resizable BAR y enlace PCIe
  if (Get-Command nvidia-smi -ErrorAction SilentlyContinue) {
    $txt = (& nvidia-smi -q -d MEMORY 2>$null) -join "`n"
    if ($txt -match 'BAR1 Memory Usage\s+Total\s+:\s+(\d+)\s*MiB') {
      $bar = [int]$Matches[1]
      if ($bar -gt 256) { [void]$items.Add((Item 'rebar' 'hardware' 'Resizable BAR' 'ok' 'activado' "El procesador ve toda la memoria de la gráfica de golpe (ventana de $bar MiB)." '' $null)) }
      else { [void]$items.Add((Item 'rebar' 'hardware' 'Resizable BAR' 'mejorable' 'desactivado' 'El procesador solo ve la memoria de la gráfica en trozos de 256 MiB. Activarlo da unos FPS más en muchos juegos.' 'BIOS → activa «Above 4G Decoding» y «Re-Size BAR Support» (hace falta tener el CSM desactivado).' $null)) }
    }
    $q = & nvidia-smi --query-gpu=name,pcie.link.gen.max,pcie.link.width.current,pcie.link.width.max --format=csv,noheader,nounits 2>$null | Select-Object -First 1
    if ($q) {
      $p = "$q" -split ',\s*'
      if ($p.Count -ge 4) {
        $anchoAct = [int]$p[2]; $anchoMax = [int]$p[3]; $v = "PCIe $($p[1]).0 x$anchoAct"
        if ($anchoAct -lt $anchoMax) { [void]$items.Add((Item 'pcie' 'hardware' 'Enlace de la gráfica' 'mal' $v "La $($p[0]) admite x$anchoMax pero va a x${anchoAct}: tiene menos ancho de banda del que puede usar." 'Comprueba que está en la ranura PCIe de arriba (la x16 conectada al procesador) y bien encajada.' $null)) }
        else { [void]$items.Add((Item 'pcie' 'hardware' 'Enlace de la gráfica' 'ok' $v "La gráfica va a x$anchoMax, el máximo que admite. En reposo baja de generación para ahorrar; al jugar sube sola." '' $null)) }
      }
    }
  }

  # pantallas: hercios y resolución
  $pant = @([PantallasOpt]::Leer())
  $n = 0
  foreach ($x in $pant) {
    $n++; $nombre = "Pantalla $n"; if ($pant.Count -eq 1) { $nombre = 'Pantalla' }
    $mon = "$($x[2])"; $donde = "Conectada a la $($x[1])"; if ($mon -and $mon -notmatch 'Gen[eé]ric|PnP') { $donde = "$mon, conectada a la $($x[1])" }
    $v = "$($x[3])×$($x[4]) a $($x[5]) Hz"
    if ([int]$x[5] -lt [int]$x[6] - 1) {
      [void]$items.Add((Item "pantalla$n" 'hardware' "Hercios · $nombre" 'mal' $v "$donde. Admite $($x[6]) Hz a esta resolución pero va a $($x[5]) Hz: los FPS por encima de $($x[5]) no se ven." "Configuración → Pantalla → Configuración de pantalla avanzada → frecuencia de actualización: $($x[6]) Hz." (Boton 'abrir' 'Abrir ajustes de pantalla' 'pantalla')))
    } else {
      $det = "$donde. Va a su máximo de hercios."
      if ([int64]$x[3] * [int64]$x[4] -lt [int64]$x[7] * [int64]$x[8]) { $det += " Ojo: admite $($x[7])×$($x[8]) y está a menos." }
      [void]$items.Add((Item "pantalla$n" 'hardware' "Hercios · $nombre" 'ok' $v $det '' $null))
    }
  }

  # discos: TRIM y espacio libre
  $haySsd = @(Get-PhysicalDisk -ErrorAction SilentlyContinue | Where-Object { "$($_.MediaType)" -eq 'SSD' }).Count -gt 0
  if ($haySsd) {
    $t = (& fsutil behavior query DisableDeleteNotify 2>$null) -join "`n"
    if ($t -match 'NTFS DisableDeleteNotify\s*=\s*(\d)') {
      if ($Matches[1] -eq '0') { [void]$items.Add((Item 'trim' 'hardware' 'TRIM de los SSD' 'ok' 'activado' 'Windows avisa al SSD de lo que se borra, así se mantiene rápido con el tiempo.' '' $null)) }
      else { [void]$items.Add((Item 'trim' 'hardware' 'TRIM de los SSD' 'mal' 'desactivado' 'Sin TRIM los SSD se van volviendo más lentos al escribir.' 'Actívalo con el botón (se puede deshacer).' (Boton 'trim' 'Activar TRIM' ''))) }
    }
  }
  $discos = @(Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3' | Where-Object { $_.Size -gt 20GB } | Sort-Object DeviceID)
  if ($discos.Count) {
    $peor = 'ok'; $partes = @()
    foreach ($dk in $discos) {
      $pct = [math]::Round(100 * $dk.FreeSpace / $dk.Size); $gbl = [math]::Round($dk.FreeSpace / 1GB)
      $partes += "$($dk.DeviceID) $gbl GB ($pct %)"
      if ($pct -lt 10) { $peor = 'mal' } elseif ($pct -lt 15 -and $peor -ne 'mal') { $peor = 'mejorable' }
    }
    $det = 'Todas las unidades tienen sitio de sobra.'; $como = ''; $acc = $null
    if ($peor -ne 'ok') { $det = 'Alguna unidad está casi llena. Un SSD por debajo del 10-15 % libre escribe más lento, y Windows necesita sitio para actualizaciones y memoria virtual.'; $como = 'Libera espacio en la sección Limpieza.'; $acc = Boton 'ir' 'Ir a Limpieza' 'limpieza' }
    [void]$items.Add((Item 'espacio' 'hardware' 'Espacio libre' $peor ($partes -join ' · ') $det $como $acc))
  }

  # Windows: modo de juego
  $auto = Leer-Reg $R_JUEGO 'AutoGameModeEnabled'
  if ($null -eq $auto -or [int]$auto -eq 1) { [void]$items.Add((Item 'modoJuego' 'windows' 'Modo de juego de Windows' 'ok' 'activado' 'Mientras juegas, Windows da prioridad al juego y no instala actualizaciones ni reinicia.' '' $null)) }
  else { [void]$items.Add((Item 'modoJuego' 'windows' 'Modo de juego de Windows' 'mejorable' 'desactivado' 'Con el modo de juego, Windows da prioridad al juego y no instala actualizaciones ni reinicia mientras juegas. Suele mejorar los mínimos de FPS.' 'Actívalo con el botón (se puede deshacer).' (Boton 'modoJuego' 'Activar el modo de juego' ''))) }

  # HAGS
  $hags = Leer-Reg $R_HAGS 'HwSchMode'
  $pend = @($ajustes.cambios | Where-Object { -not $_.deshecho -and $_.reinicio -and [int64]$_.t -gt $arranque -and $_.id -eq 'hags' }).Count -gt 0
  if ($null -eq $hags) { [void]$items.Add((Item 'hags' 'windows' 'Programación de GPU por hardware (HAGS)' 'info' 'no disponible' 'Windows no lo ofrece con esta gráfica o este driver.' '' $null)) }
  elseif ([int]$hags -eq 2) {
    $det = 'La gráfica organiza su propio trabajo: algo menos de latencia y de carga para el procesador.'; if ($pend) { $det += ' Hace falta reiniciar para que se aplique.' }
    [void]$items.Add((Item 'hags' 'windows' 'Programación de GPU por hardware (HAGS)' 'ok' 'activada' $det '' $null))
  } else {
    $det = 'Si la activas, la gráfica organiza su propio trabajo: algo menos de latencia. Si después notas tirones en algún juego, vuelve a quitarla.'; if ($pend) { $det += ' Hace falta reiniciar para que se aplique.' }
    [void]$items.Add((Item 'hags' 'windows' 'Programación de GPU por hardware (HAGS)' 'mejorable' 'desactivada' $det 'Actívala con el botón y reinicia (se puede deshacer).' (Boton 'hags' 'Activar HAGS' '')))
  }

  # grabación de Xbox en segundo plano
  $dvr = Leer-Reg $R_DVR2 'GameDVR_Enabled'; $hist = Leer-Reg $R_DVR 'HistoricalCaptureEnabled'
  if ($null -ne $hist -and [int]$hist -eq 1 -and -not ($null -ne $dvr -and [int]$dvr -eq 0)) {
    [void]$items.Add((Item 'grabacion' 'windows' 'Grabación en segundo plano (Xbox)' 'mal' 'grabando siempre' 'Windows graba sin parar los últimos minutos de cada juego por si quieres guardarlos. Gasta gráfica y disco y quita FPS.' 'Apágala con el botón (se puede deshacer). Win+Alt+R sigue grabando cuando tú quieras.' (Boton 'grabacion' 'Apagar la grabación en segundo plano' '')))
  } else {
    $v = 'apagada'; if ($null -ne $dvr -and [int]$dvr -eq 0) { $v = 'captura de Xbox apagada' }
    [void]$items.Add((Item 'grabacion' 'windows' 'Grabación en segundo plano (Xbox)' 'ok' $v 'No está grabando en segundo plano.' '' $null))
  }

  # integridad de memoria (VBS/HVCI): solo informa
  $dg = Get-CimInstance -Namespace root\Microsoft\Windows\DeviceGuard -ClassName Win32_DeviceGuard -ErrorAction SilentlyContinue
  if ($dg) {
    $hvci = @($dg.SecurityServicesRunning) -contains 2
    if ($hvci) { [void]$items.Add((Item 'vbs' 'windows' 'Integridad de memoria (VBS)' 'info' 'activada' 'Protege el núcleo de Windows contra drivers maliciosos, pero en algunos juegos cuesta un 5-10 % de FPS. Es un cambio de seguridad: lo decides tú.' 'Si quieres quitarla: Seguridad de Windows → Seguridad del dispositivo → Aislamiento del núcleo.' $null)) }
    else { [void]$items.Add((Item 'vbs' 'windows' 'Integridad de memoria (VBS)' 'info' 'desactivada' 'No resta rendimiento. Es una protección extra contra drivers maliciosos; con ella activa algunos juegos pierden un 5-10 % de FPS.' '' $null)) }
  }

  # plan de energía
  $sal = "$(& powercfg.exe /getactivescheme 2>$null)"
  if ($sal -match '([0-9a-f-]{36})\s*\((.+)\)') {
    $guid = $Matches[1]; $nom = $Matches[2]
    if ($guid -eq $AHORRO) { [void]$items.Add((Item 'energia' 'windows' 'Plan de energía' 'mal' $nom 'El plan de ahorro limita el procesador: en juegos se nota mucho.' 'Cámbialo en la sección Control.' (Boton 'ir' 'Ir a Control' 'control'))) }
    else { [void]$items.Add((Item 'energia' 'windows' 'Plan de energía' 'ok' $nom 'No limita el procesador. En los Ryzen el plan Equilibrado ya sube a tope cuando hace falta.' '' $null)) }
  }

  # Minecraft: gráfica de Java y memoria
  $mcr = Leer-Minecraft
  $graficas = @(Get-CimInstance Win32_VideoController | Where-Object { "$($_.Name)" -notmatch 'Basic|Remote|Virtual|Parsec|Meta|Mirror' })
  if ($graficas.Count -ge 2 -and @($mcr.javas).Count) {
    $faltan = @(Java-SinGrafica $mcr.javas)
    if ($faltan.Count) {
      [void]$items.Add((Item 'gpuJava' 'windows' 'Minecraft en la gráfica buena' 'mejorable' "$($faltan.Count) de $(@($mcr.javas).Count) Java sin asignar" "Tienes dos gráficas ($(@($graficas | ForEach-Object { $_.Name }) -join ' y ')). Si Java no está asignado a la de alto rendimiento, Windows puede usar la integrada y Minecraft va mucho peor." 'Asígnalos con el botón (se puede deshacer).' (Boton 'gpuJava' 'Usar la gráfica de alto rendimiento' '')))
    } else {
      [void]$items.Add((Item 'gpuJava' 'windows' 'Minecraft en la gráfica buena' 'ok' "$(@($mcr.javas).Count) Java asignados" 'Todos los Java de Minecraft están asignados a la gráfica de alto rendimiento.' '' $null))
    }
  }
  $mem = @($mcr.filas)
  if ($mem.Count) {
    $ram = [int](((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory) / 1MB)
    $limite = [math]::Min(12288, [int]($ram / 2))
    $hace30 = (Ms (Get-Date)) - 30 * 86400000
    $malas = @($mem | Where-Object { $_.ultima -and $_.ultima -gt $hace30 -and ($_.mb -lt 2048 -or ($_.mods -gt 20 -and $_.mb -lt 3072) -or $_.mb -gt $limite) })
    foreach ($f in $mem) {
      $f['valoracion'] = 'ok'
      if ($f.mb -lt 2048) { $f['valoracion'] = 'poca' } elseif ($f.mods -gt 20 -and $f.mb -lt 3072) { $f['valoracion'] = 'justa' } elseif ($f.mb -gt $limite) { $f['valoracion'] = 'mucha' }
    }
    if ($malas.Count) { [void]$items.Add((Item 'mcMemoria' 'windows' 'Memoria de Minecraft' 'mejorable' "$($malas.Count) instalación(es) para revisar" 'Alguna instalación que usas tiene poca memoria para los mods que lleva, o tanta que Java tarda más en liberarla (tirones). Mira la tabla de Minecraft.' 'Prism: Editar instancia → Ajustes → Memoria. Launcher oficial: Instalaciones → Editar → Más opciones → -Xmx.' $null)) }
    else { [void]$items.Add((Item 'mcMemoria' 'windows' 'Memoria de Minecraft' 'ok' "$($mem.Count) instalaciones" 'Las instalaciones que usas tienen una memoria razonable.' '' $null)) }
  }

  # arranque de Windows (medido por el monitor en cada arranque)
  $arq = Leer-Arranques; $script:arranques = $arq
  $u = @($arq.arranques | Where-Object { $null -ne $_.listo -or $null -ne $_.escritorio }) | Select-Object -First 1
  if ($u) {
    $seg = $u.listo; if ($null -eq $seg) { $seg = $u.escritorio }
    $v = "$seg s hasta tenerlo listo"
    $det = ''; if ($null -ne $u.escritorio) { $det = "Desde que inicias sesión: escritorio a los $($u.escritorio) s" }
    if ($null -ne $u.listo) { if ($det) { $det += ', ' } else { $det = 'Desde que inicias sesión: ' }; $det += "todo cargado (el procesador ya tranquilo) a los $($u.listo) s." } else { $det += '. El procesador no llegó a calmarse en 25 min.' }
    $top = @($u.culpables | Where-Object { $_.nombre -notin 'System', 'Idle' } | Select-Object -First 3 | ForEach-Object { "$($_.nombre) ($($_.cpuS) s de procesador)" })
    if ($top.Count) { $det += " Lo que más cargó: $($top -join ', ')." }
    $niv = 'ok'; if ($null -eq $u.listo -or $seg -gt 120) { $niv = 'mal' } elseif ($seg -gt 60) { $niv = 'mejorable' }
    $como = ''; $acc = $null; if ($niv -ne 'ok') { $como = 'Quita del inicio los programas que no necesites nada más encender (sección Inicio de Windows).'; $acc = Boton 'ir' 'Ir a Inicio de Windows' 'inicio' }
    [void]$items.Add((Item 'arranque' 'sistema' 'Tiempo de arranque' $niv $v $det $como $acc))
  } else {
    $v = 'sin medir'; $det = 'Se mide solo en cada arranque del PC: desde que inicias sesión hasta el escritorio y hasta que todo termina de cargar.'
    if ($arq.midiendo) { $v = 'midiendo…'; $det = 'Midiendo este arranque: termina cuando el procesador se calma.' }
    [void]$items.Add((Item 'arranque' 'sistema' 'Tiempo de arranque' 'info' $v $det '' $null))
  }
  # inicio rápido y días sin reiniciar
  $rapido = Leer-Reg 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power' 'HiberbootEnabled'
  $hiber = Leer-Reg 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power' 'HibernateEnabled'
  $rapidoOn = $null -ne $rapido -and [int]$rapido -eq 1 -and -not ($null -ne $hiber -and [int]$hiber -eq 0)
  if ($rapidoOn) { [void]$items.Add((Item 'inicioRapido' 'sistema' 'Inicio rápido de Windows' 'mejorable' 'activado' 'Con el inicio rápido, «Apagar» no reinicia Windows de verdad: guarda el sistema en disco y lo recupera al encender. Se acumulan fallos de drivers y memoria ocupada, y algunas actualizaciones no terminan.' 'Desactívalo con el botón (se puede deshacer). Encender tardará unos segundos más.' (Boton 'inicioRapido' 'Desactivar el inicio rápido' ''))) }
  else { [void]$items.Add((Item 'inicioRapido' 'sistema' 'Inicio rápido de Windows' 'ok' 'desactivado' 'Cada vez que apagas, Windows arranca de cero.' '' $null)) }
  $dias = [math]::Floor(((Ms (Get-Date)) - $arranque) / 86400000)
  $vReinicio = "hace $dias días"; if ($dias -lt 1) { $vReinicio = 'hoy' } elseif ($dias -eq 1) { $vReinicio = 'hace 1 día' }
  $nota = ''; if ($rapidoOn) { $nota = ' Ojo: con el inicio rápido, apagar no cuenta; solo «Reiniciar».' }
  if ($dias -ge 7) { [void]$items.Add((Item 'reinicio' 'sistema' 'Último reinicio de verdad' 'mejorable' $vReinicio "Windows lleva $dias días sin arrancar de cero. Con el tiempo se va quedando memoria ocupada y las actualizaciones esperan.$nota" 'Reinicia el PC cuando te venga bien (Inicio → Reiniciar).' $null)) }
  else { [void]$items.Add((Item 'reinicio' 'sistema' 'Último reinicio de verdad' 'ok' $vReinicio "Windows arrancó de cero hace poco.$nota" '' $null)) }

  $script:items = $items.ToArray(); $script:mem = $mem; $script:limite = $limite
  Publicar
}
# monta el JSON de la sección con lo último comprobado y el consumo al día (se llama también cada minuto)
function Publicar {
  $lista = New-Object System.Collections.ArrayList
  foreach ($x in @($script:items)) { if ($x) { [void]$lista.Add($x) } }
  $rHoy = Med 'usoHoy'; $rSem = Med 'usoSemana'
  # consumo en segundo plano: un programa que se come de media más de un 3 % del procesador sin usarlo
  $gloton = @($rSem.procs | Where-Object { $_.cpu -ge 3 -and $_.n -notin 'System', 'Memory Compression' })
  if ($rSem.horas -ge 1) {
    if ($gloton.Count) { [void]$lista.Add((Item 'segundoPlano' 'sistema' 'Consumo en segundo plano' 'mejorable' "$($gloton.Count) programa(s) gastando" "Sin que los uses, $(@($gloton | Select-Object -First 3 | ForEach-Object { "$($_.n) ($($_.cpu) % del procesador de media)" }) -join ', '). Mira la tabla de abajo." 'Si no los necesitas abiertos, ciérralos o quítalos del inicio.' (Boton 'ir' 'Ir a Inicio de Windows' 'inicio'))) }
    else { [void]$lista.Add((Item 'segundoPlano' 'sistema' 'Consumo en segundo plano' 'ok' "$($rSem.horas) h medidas" 'Ningún programa se come el procesador sin que lo uses.' '' $null)) }
  }
  $fugas = @(Med 'fugas')
  if ($fugas.Count) { [void]$lista.Add((Item 'fugas' 'sistema' 'Memoria que no para de crecer' 'mejorable' "$($fugas.Count) programa(s)" "$(@($fugas | Select-Object -First 3 | ForEach-Object { "$($_.nombre): de $($_.desdeMB) a $($_.ahoraMB) MB en $($_.horas) h" }) -join '; '). Puede ser una fuga de memoria." 'Ciérralo y vuelve a abrirlo; si pasa siempre, actualízalo.' $null)) }
  elseif (Med 'ramMirada') { [void]$lista.Add((Item 'fugas' 'sistema' 'Memoria que no para de crecer' 'ok' 'ninguno' 'Ningún programa va acumulando memoria sin parar (se mira cada 10 min durante las últimas 24 h).' '' $null)) }
  $l = $lista.ToArray()
  $nMal = @($l | Where-Object { $_.nivel -eq 'mal' }).Count; $nMej = @($l | Where-Object { $_.nivel -eq 'mejorable' }).Count
  $cambios = @($ajustes.cambios | Sort-Object { [int64]$_.t } -Descending)
  $arranque = Ms (Get-CimInstance Win32_OperatingSystem).LastBootUpTime
  $estado.optJson = ConvertTo-Json -InputObject ([ordered]@{ t = Ms (Get-Date); arranque = $arranque; comprobaciones = $l; minecraft = @($script:mem); limiteMb = $script:limite; prism = @(Carpetas-Prism)
      cambios = $cambios; arranques = (Leer-Arranques); usoHoy = $rHoy; usoSemana = $rSem; fugas = $fugas; partidas = @(Med 'partidas'); error = $estado.optError }) -Depth 7 -Compress
  $estado.optResumen = [ordered]@{ t = Ms (Get-Date); mal = $nMal; mejorable = $nMej }
}

# ---- acciones (las pide la página cuando el usuario pulsa un botón) ----
function Hacer($p) {
  $estado.optError = $null
  try {
    switch ($p.tipo) {
      'modoJuego' {
        $antes = @{ auto = Leer-Reg $R_JUEGO 'AutoGameModeEnabled'; allow = Leer-Reg $R_JUEGO 'AllowAutoGameMode' }
        Poner-Reg $R_JUEGO 'AutoGameModeEnabled' 1; Poner-Reg $R_JUEGO 'AllowAutoGameMode' 1
        Anotar 'modoJuego' 'Activado el modo de juego de Windows' $antes $false
      }
      'hags' {
        $antes = @{ v = Leer-Reg $R_HAGS 'HwSchMode' }
        Poner-Reg $R_HAGS 'HwSchMode' 2
        Anotar 'hags' 'Activada la programación de GPU por hardware (HAGS)' $antes $true
      }
      'grabacion' {
        $antes = @{ v = Leer-Reg $R_DVR 'HistoricalCaptureEnabled' }
        Poner-Reg $R_DVR 'HistoricalCaptureEnabled' 0
        Anotar 'grabacion' 'Apagada la grabación en segundo plano de Xbox' $antes $false
      }
      'gpuJava' {
        $faltan = @(Java-SinGrafica (Leer-Minecraft).javas)
        if (-not $faltan.Count) { return }
        $previos = @{}
        foreach ($r in $faltan) { $previos[$r] = Leer-Reg $R_GPU $r; Poner-Reg $R_GPU $r 'GpuPreference=2;' 'String' }
        Anotar 'gpuJava' "Java de Minecraft asignado a la gráfica de alto rendimiento ($($faltan.Count))" @{ previos = $previos } $false
      }
      'inicioRapido' {
        $antes = @{ v = Leer-Reg 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power' 'HiberbootEnabled' }
        Poner-Reg 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power' 'HiberbootEnabled' 0
        Anotar 'inicioRapido' 'Desactivado el inicio rápido de Windows' $antes $false
      }
      'trim' {
        & fsutil behavior set DisableDeleteNotify 0 | Out-Null
        Anotar 'trim' 'Activado el TRIM de los SSD' @{ v = 1 } $false
      }
      'abrir' { if ($ABRIR[$p.id]) { Start-Process $ABRIR[$p.id] } }
      'deshacer' {
        $c = $ajustes.cambios | Where-Object { "$($_.t)" -eq "$($p.id)" -and -not $_.deshecho } | Select-Object -First 1
        if (-not $c) { return }
        $a = $c.antes
        switch ($c.id) {
          'modoJuego' { Poner-Reg $R_JUEGO 'AutoGameModeEnabled' $a.auto; Poner-Reg $R_JUEGO 'AllowAutoGameMode' $a.allow }
          'hags' { Poner-Reg $R_HAGS 'HwSchMode' $a.v }
          'grabacion' { Poner-Reg $R_DVR 'HistoricalCaptureEnabled' $a.v }
          'gpuJava' {
            $prev = $a.previos
            $claves = @(); if ($prev -is [hashtable]) { $claves = @($prev.Keys) } else { $claves = @($prev.PSObject.Properties | ForEach-Object { $_.Name }) }
            foreach ($r in $claves) { $v = $prev.$r; if ($null -eq $v) { Poner-Reg $R_GPU $r $null } else { Poner-Reg $R_GPU $r "$v" 'String' } }
          }
          'inicioRapido' { Poner-Reg 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power' 'HiberbootEnabled' $a.v }
          'trim' { & fsutil behavior set DisableDeleteNotify 1 | Out-Null }
        }
        $c.deshecho = $true; Guardar-Ajustes
      }
    }
  } catch { $estado.optError = "No se pudo: $($_.Exception.Message)" }
}

for ($i = 0; $i -lt 50 -and $estado.seguir -and -not $estado.medOpt; $i++) { Start-Sleep -Milliseconds 100 }
while ($estado.seguir) {
  try { Comprobar } catch { $estado.optError = "$_" }
  $estado.listos.Enqueue("optimizacion")
  $estado.optPedir = $false
  for ($i = 0; $i -lt 600 -and $estado.seguir -and -not $estado.optPedir; $i++) {
    $p = $null; $hubo = $false
    while ($estado.optPedidos.TryDequeue([ref]$p)) { Hacer $p; $hubo = $true }
    if ($hubo) { break }
    if ($i % 60 -eq 59) { try { Publicar } catch {} }
    Start-Sleep 1
  }
}