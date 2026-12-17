# Hilo de la sección Conexión: estado e historial de la antena Starlink, tarjeta de red y DNS del
# adaptador con salida a internet, y las pruebas que pide la página (calidad/bufferbloat y DNS).
# Los cambios (DNS y ahorro de energía de la tarjeta) solo se hacen cuando el usuario pulsa el botón,
# y lo anterior se guarda en conexion-ajustes.json para poder deshacerlos.
param($estado, $raiz)
$ErrorActionPreference = 'SilentlyContinue'
function Ms($fecha) { [int64](($fecha.ToUniversalTime() - [datetime]'1970-01-01').TotalMilliseconds) }
function Avisar($k, $texto) { $estado.avisosExternos.Enqueue(@{ k = $k; texto = $texto }) }

# proveedores de DNS que se comparan y se pueden poner (la página solo manda el id)
$DNS = [ordered]@{
  cloudflare = @{ nombre = 'Cloudflare'; ips = @('1.1.1.1', '1.0.0.1') }
  google     = @{ nombre = 'Google'; ips = @('8.8.8.8', '8.8.4.4') }
  quad9      = @{ nombre = 'Quad9'; ips = @('9.9.9.9', '149.112.112.112') }
  opendns    = @{ nombre = 'OpenDNS'; ips = @('208.67.222.222', '208.67.220.220') }
  adguard    = @{ nombre = 'AdGuard (bloquea anuncios)'; ips = @('94.140.14.14', '94.140.15.15') }
}
$DOMINIOS = 'google.com', 'youtube.com', 'wikipedia.org', 'amazon.es', 'twitch.tv', 'discord.com', 'steampowered.com', 'microsoft.com', 'whatsapp.net', 'reddit.com', 'github.com', 'minecraft.net'
# ajustes de ahorro de energía de la tarjeta (Realtek, Intel...) que pueden meter microcortes o latencia
$AHORRO = [ordered]@{ EnableGreenEthernet = 'Ethernet ecológico'; PowerSavingMode = 'Modo de ahorro de energía'; '*EEE' = 'Ethernet de consumo eficiente (EEE)'
  AdvancedEEE = 'EEE avanzado'; EnablePME = 'Ahorro PME'; '*SelectiveSuspend' = 'Suspensión selectiva'; ULPMode = 'Modo de muy bajo consumo'; EEELinkAdvertisement = 'EEE (anuncio)' }

$archAjustes = Join-Path $raiz 'conexion-ajustes.json'
$ajustes = @{}
if (Test-Path $archAjustes) { try { $j = ConvertFrom-Json ([IO.File]::ReadAllText($archAjustes)); foreach ($p in $j.PSObject.Properties) { $ajustes[$p.Name] = $p.Value } } catch {} }
function Guardar-Ajustes { try { [IO.File]::WriteAllText("$archAjustes.tmp", (ConvertTo-Json -InputObject $ajustes -Depth 4 -Compress)); Move-Item "$archAjustes.tmp" $archAjustes -Force } catch {} }

$antena = $null; $antenaT = 0; $antenaError = $null; $hist = $null; $histT = [datetime]::MinValue

# registro de cortes de la antena: la antena solo guarda los de desde que se encendió (se borran al
# reiniciarla), así que se copian aquí cada pocos minutos para tener días y semanas (para reclamar a Starlink)
$archRegistro = Join-Path $raiz 'starlink-cortes.json'
$registro = New-Object 'System.Collections.Generic.SortedDictionary[int64,object]'
if (Test-Path $archRegistro) { try { foreach ($x in (ConvertFrom-Json ([IO.File]::ReadAllText($archRegistro)))) { $registro[[int64]$x.i] = [ordered]@{ i = [int64]$x.i; d = [double]$x.d } } } catch {} }
$registroJson = 'null'; $histLento = [datetime]::MinValue
function Anotar-Cortes($h) {
  $nuevos = 0
  foreach ($c in @($h.cortes)) {
    $i = [int64][math]::Round($c.inicioMs / 1000) * 1000   # al segundo: el mismo corte llega igual en cada lectura
    if ($i -le 0 -or $registro.ContainsKey($i)) { continue }
    $registro[$i] = [ordered]@{ i = $i; d = [math]::Round([double]$c.durS, 1) }; $nuevos++
  }
  $limite = (Ms (Get-Date)) - 90L * 86400000
  foreach ($k in @($registro.Keys)) { if ($k -lt $limite) { [void]$registro.Remove($k) } else { break } }
  if ($nuevos) { try { [IO.File]::WriteAllText("$archRegistro.tmp", (ConvertTo-Json -InputObject @($registro.Values) -Compress)); Move-Item "$archRegistro.tmp" $archRegistro -Force } catch {} }
  Resumir-Registro   # siempre: al cambiar de día se mueve la ventana de 30 días
}
# resumen para la página: por día (30 días), por hora del día (30 días) y la lista completa (90 días)
function Resumir-Registro {
  $hoy = (Get-Date).Date; $dias = [ordered]@{}
  for ($k = 29; $k -ge 0; $k--) { $dias[$hoy.AddDays(-$k).ToString('yyyy-MM-dd')] = [ordered]@{ dia = $hoy.AddDays(-$k).ToString('yyyy-MM-dd'); n = 0; seg = 0.0; largos = 0; max = 0.0 } }
  $horas = New-Object 'int[]' 24; $desde = Ms $hoy.AddDays(-29)
  foreach ($x in $registro.Values) {
    if ($x.i -lt $desde) { continue }
    $f = [DateTimeOffset]::FromUnixTimeMilliseconds($x.i).LocalDateTime; $dia = $dias[$f.ToString('yyyy-MM-dd')]
    if ($dia) { $dia.n++; $dia.seg += $x.d; if ($x.d -ge 5) { $dia.largos++ }; if ($x.d -gt $dia.max) { $dia.max = $x.d } }
    if ($x.d -ge 1) { $horas[$f.Hour]++ }
  }
  foreach ($d in $dias.Values) { $d.seg = [math]::Round($d.seg, 1) }
  $primero = $(foreach ($k in $registro.Keys) { $k; break })
  $script:registroJson = ConvertTo-Json -Compress -Depth 4 -InputObject ([ordered]@{ dias = @($dias.Values); horas = @($horas | ForEach-Object { [int]$_ }); desde = $primero; total = $registro.Count
      lista = @($registro.Values | ForEach-Object { , @($_.i, $_.d) }) })
}
$adaptador = $null; $adaptadorT = [datetime]::MinValue
$prueba = $null; $pruebaRes = $null; $dnsRes = $ajustes.ultimoDns; $dnsCorriendo = $false; $mensaje = $null
$alertasVistas = @{}
foreach ($n in @($estado.alertasAntena)) { if ($null -ne $n) { $alertasVistas[[int]$n] = $true } }   # las que ya avisó el monitor
$ALERTAS = @{ 1 = 'los motores de la antena están atascados'; 2 = 'la antena va más lenta por calor'; 3 = 'la antena se ha apagado por calor'
  4 = 'el mástil no está vertical'; 5 = 'la antena está en una ubicación distinta a la registrada'; 6 = 'el cable de la antena negocia una velocidad baja'
  10 = 'la fuente de la antena va más lenta por calor' }

function Leer-Adaptador {
  $c = Get-NetIPConfiguration | Where-Object { $_.IPv4DefaultGateway -and $_.NetAdapter.Status -eq 'Up' } | Select-Object -First 1
  if (-not $c) { return $null }
  $a = $c.NetAdapter
  $props = @(Get-NetAdapterAdvancedProperty -Name $a.Name -AllProperties)
  $ahorro = @(foreach ($k in $AHORRO.Keys) { $p = $props | Where-Object { $_.RegistryKeyword -eq $k } | Select-Object -First 1
      if ($p -and $null -ne $p.RegistryValue) { [ordered]@{ clave = $k; nombre = $(if ($p.DisplayName) { "$($p.DisplayName)" } else { $AHORRO[$k] }); valor = "$($p.DisplayValue)"; activo = "$($p.RegistryValue[0])" -ne '0' } } })
  $dns4 = @((Get-DnsClientServerAddress -InterfaceIndex $a.ifIndex -AddressFamily IPv4).ServerAddresses)
  $dns6 = @((Get-DnsClientServerAddress -InterfaceIndex $a.ifIndex -AddressFamily IPv6).ServerAddresses)
  $reg = Get-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\$($a.InterfaceGuid)"
  $fijo = [bool]"$($reg.NameServer)"
  $prov = $null; foreach ($k in $DNS.Keys) { if ($dns4.Count -and $DNS[$k].ips -contains $dns4[0]) { $prov = $k } }
  [ordered]@{ nombre = "$($a.Name)"; descripcion = "$($a.InterfaceDescription)"; velocidad = "$($a.LinkSpeed)"; bps = [int64]$a.ReceiveLinkSpeed
    wifi = ("$($a.PhysicalMediaType)" -match '802\.11|Wireless' -or "$($a.InterfaceDescription)" -match 'Wi-?Fi|Wireless'); ifIndex = $a.ifIndex
    puerta = "$($c.IPv4DefaultGateway.NextHop)"; dns4 = $dns4; dns6 = $dns6; dnsFijo = $fijo; dnsProveedor = $prov; ahorro = $ahorro
    ahorroGuardado = [bool]$ajustes.ahorro; dnsGuardado = [bool]$ajustes.dns }
}

function Probar-Dns {
  $a = $adaptador
  $lista = New-Object System.Collections.Generic.List[object]
  if ($a -and $a.puerta) { $lista.Add(@{ id = 'router'; nombre = 'Router (automático)'; ip = $a.puerta }) }
  if ($a) { foreach ($ip in $a.dns6) { if ($ip -notmatch '^fec0:') { $lista.Add(@{ id = 'router6'; nombre = 'Router por IPv6 (automático)'; ip = $ip }); break } } }
  foreach ($k in $DNS.Keys) { $lista.Add(@{ id = $k; nombre = $DNS[$k].nombre; ip = $DNS[$k].ips[0] }) }
  $tiempos = @{}; foreach ($s in $lista) { $tiempos[$s.ip] = New-Object System.Collections.Generic.List[double] }
  # 2 vueltas intercaladas (cada dominio a todos los servidores seguidos, en las mismas condiciones)
  foreach ($vuelta in 1, 2) { foreach ($d in $DOMINIOS) { foreach ($s in $lista) { $tiempos[$s.ip].Add([Dns]::Consultar($s.ip, $d, 1500)) } } }
  $res = @(foreach ($s in $lista) {
      $v = $tiempos[$s.ip]; $ok = @($v | Where-Object { $_ -ge 0 } | Sort-Object)
      [ordered]@{ id = $s.id; nombre = $s.nombre; ip = $s.ip; mediana = $(if ($ok.Count) { $ok[[int][math]::Floor($ok.Count / 2)] } else { $null })
        p90 = $(if ($ok.Count) { $ok[[math]::Min($ok.Count - 1, [int][math]::Floor($ok.Count * 0.9))] } else { $null }); fallos = $v.Count - $ok.Count; n = $v.Count }
    })
  [ordered]@{ t = Ms (Get-Date); servidores = $res }
}

function Hacer($p) {
  switch ($p.tipo) {
    'calidad' {
      if ($prueba -and -not $prueba.Terminada) { return }
      $script:prueba = New-Object PruebaRed; $script:pruebaRes = $null; $prueba.Empezar()
    }
    'cancelar' { if ($prueba) { $prueba.Cancelar() } }
    'dns' { $script:dnsCorriendo = $true; Publicar; $script:dnsRes = Probar-Dns; $script:dnsCorriendo = $false; $ajustes.ultimoDns = $dnsRes; Guardar-Ajustes }
    'ponerDns' {
      $a = $adaptador; if (-not $a) { return }
      if (-not $ajustes.dns) { $ajustes.dns = [ordered]@{ fijo = $a.dnsFijo; ips = @($a.dns4) }; Guardar-Ajustes }
      if ($p.id -eq 'router') { Set-DnsClientServerAddress -InterfaceIndex $a.ifIndex -ResetServerAddresses }
      elseif ($DNS.Contains($p.id)) { Set-DnsClientServerAddress -InterfaceIndex $a.ifIndex -ServerAddresses $DNS[$p.id].ips }
      Clear-DnsClientCache
      $script:mensaje = @{ t = Ms (Get-Date); texto = "DNS cambiado a $(if ($p.id -eq 'router') { 'automático (router)' } else { $DNS[$p.id].nombre })." }
    }
    'deshacerDns' {
      $a = $adaptador; $g = $ajustes.dns; if (-not $a -or -not $g) { return }
      if ($g.fijo -and @($g.ips).Count) { Set-DnsClientServerAddress -InterfaceIndex $a.ifIndex -ServerAddresses @($g.ips) } else { Set-DnsClientServerAddress -InterfaceIndex $a.ifIndex -ResetServerAddresses }
      Clear-DnsClientCache; $ajustes.Remove('dns'); Guardar-Ajustes
      $script:mensaje = @{ t = Ms (Get-Date); texto = 'DNS como estaba antes.' }
    }
    'quitarAhorro' {
      $a = $adaptador; if (-not $a) { return }
      $activos = @($a.ahorro | Where-Object { $_.activo })
      if (-not $activos.Count) { return }
      if (-not $ajustes.ahorro) { $g = [ordered]@{ adaptador = $a.nombre }; foreach ($x in $a.ahorro) { $g[$x.clave] = (Get-NetAdapterAdvancedProperty -Name $a.nombre -RegistryKeyword $x.clave).RegistryValue[0] }; $ajustes.ahorro = $g; Guardar-Ajustes }
      foreach ($x in $activos) { Set-NetAdapterAdvancedProperty -Name $a.nombre -RegistryKeyword $x.clave -RegistryValue 0 -NoRestart }
      Restart-NetAdapter -Name $a.nombre -Confirm:$false
      $script:mensaje = @{ t = Ms (Get-Date); texto = "Ahorro de energía de la tarjeta quitado ($($activos.Count) ajustes). La red se ha reiniciado unos segundos." }
    }
    'restaurarAhorro' {
      $g = $ajustes.ahorro; if (-not $g) { return }
      # $g es un diccionario si se guardó en esta sesión o un objeto si viene del archivo
      $pares = @{}; if ($g -is [Collections.IDictionary]) { foreach ($k in $g.Keys) { $pares[$k] = $g[$k] } } else { foreach ($pr in $g.PSObject.Properties) { $pares[$pr.Name] = $pr.Value } }
      $nombre = "$($pares.adaptador)"
      foreach ($k in $pares.Keys) { if ($k -ne 'adaptador' -and $AHORRO.Contains($k)) { Set-NetAdapterAdvancedProperty -Name $nombre -RegistryKeyword $k -RegistryValue "$($pares[$k])" -NoRestart } }
      Restart-NetAdapter -Name $nombre -Confirm:$false
      $ajustes.Remove('ahorro'); Guardar-Ajustes
      $script:mensaje = @{ t = Ms (Get-Date); texto = 'Ahorro de energía de la tarjeta como estaba antes.' }
    }
  }
  $script:adaptadorT = [datetime]::MinValue
}

function Resumen-Pings($l) {
  $ok = @($l | Where-Object { $_ -ge 0 } | Sort-Object)
  if (-not $ok.Count) { return [ordered]@{ n = @($l).Count; perdidos = @($l).Count } }
  [ordered]@{ n = @($l).Count; perdidos = @($l).Count - $ok.Count; mediana = $ok[[int][math]::Floor($ok.Count / 2)]; p90 = $ok[[math]::Min($ok.Count - 1, [int][math]::Floor($ok.Count * 0.9))]; max = $ok[-1] }
}
function Publicar {
  $p = $null
  if ($prueba) {
    $p = [ordered]@{ fase = $prueba.Fase; terminada = $prueba.Terminada; progreso = [math]::Round($prueba.Progreso(), 2); error = $prueba.Error; destino = $prueba.Destino
      reposo = Resumen-Pings $prueba.Copia($prueba.PingReposo); bajada = Resumen-Pings $prueba.Copia($prueba.PingBajada); subida = Resumen-Pings $prueba.Copia($prueba.PingSubida)
      bajadaMbps = $prueba.BajadaMbps; subidaMbps = $prueba.SubidaMbps; mb = [math]::Round($prueba.BytesTotales / 1MB); t = Ms $prueba.Inicio }
    if ($prueba.Terminada -and -not $pruebaRes) { $script:pruebaRes = $p; $ajustes.ultimaPrueba = $p; Guardar-Ajustes }
  } elseif ($ajustes.ultimaPrueba) { $p = $ajustes.ultimaPrueba }
  $o = [ordered]@{ t = Ms (Get-Date); antena = $antena; antenaT = $antenaT; antenaError = $antenaError; historial = $hist; registro = $null; adaptador = $adaptador
    prueba = $p; dns = $dnsRes; dnsCorriendo = $dnsCorriendo; mensaje = $mensaje; proveedoresDns = @($DNS.Keys | ForEach-Object { [ordered]@{ id = $_; nombre = $DNS[$_].nombre; ips = $DNS[$_].ips } }) }
  $estado.conexJson = (ConvertTo-Json -InputObject $o -Depth 6 -Compress).Replace('"registro":null', '"registro":' + $registroJson)
  $estado.conexResumen = $(if ($antena) { [ordered]@{ latMs = $antena.latMs; perdida = $antena.perdida; obstruido = $antena.obstruido; alertas = @($antena.alertas).Count } } else { $null })
}

$vuelta = 0
while ($estado.seguir) {
  $t0 = Get-Date; $vuelta++
  $mirando = ((Ms $t0) - [int64]$estado.conexVista) -lt 20000
  try {
    $p = $null; while ($estado.conexPedidos.TryDequeue([ref]$p)) { try { Hacer $p } catch { $mensaje = @{ t = Ms (Get-Date); texto = "No se pudo: $_"; mal = $true } } }

    # antena: cada 2 s con la sección abierta, cada 10 s si no (577 bytes por la red de casa)
    if ($mirando -or $vuelta % 10 -eq 1) {
      try { $e = [Antena]::Estado(2500); if ($e) { $antena = $e; $antenaT = Ms $t0; $antenaError = $null } else { $antenaError = 'respuesta vacía' } }
      catch { $antenaError = "$($_.Exception.InnerException.Message)"; if (-not $antenaError) { $antenaError = "$_" }; if ((Ms $t0) - $antenaT -gt 60000) { $antena = $null } }
      if ($antena) {
        foreach ($n in @($antena.alertas)) {
          if ($ALERTAS.ContainsKey([int]$n) -and -not $alertasVistas[[int]$n]) { Avisar "starlink$n" "Starlink: $($ALERTAS[[int]$n])." }
          $alertasVistas[[int]$n] = $true
        }
        foreach ($n in @($alertasVistas.Keys)) { if (@($antena.alertas) -notcontains $n) { $alertasVistas.Remove($n) } }
      }
    }
    # historial: cada 10 s con la sección abierta; cada 5 min si no, solo para apuntar los cortes
    if (($mirando -and (-not $hist -or ($t0 - $histT).TotalSeconds -ge 10)) -or ($t0 - $histLento).TotalMinutes -ge 5) {
      $histT = $t0; $histLento = $t0
      try { $h = [Antena]::Historial(4000); if ($h) { $hist = $(if ($mirando) { $h } else { $null }); Anotar-Cortes $h } } catch {}
    }
    if (($t0 - $adaptadorT).TotalSeconds -ge $(if ($mirando) { 15 } else { 120 })) { $adaptadorT = $t0; $adaptador = Leer-Adaptador }
    Publicar
  } catch {}
  $espera = $(if ($prueba -and -not $prueba.Terminada) { 500 } else { 1000 })
  $resto = $espera - ((Get-Date) - $t0).TotalMilliseconds
  if ($resto -gt 0) { Start-Sleep -Milliseconds ([int]$resto) }
}
if ($prueba) { $prueba.Cancelar() }
