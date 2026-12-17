# Hilo de la sección Seguridad. Solo mira: no cambia nada de Windows.
#  - Procesos (árbol, ruta, firma digital y señales raras), programas conectados a internet y puertos abiertos: cada 15 s
#    con la sección abierta, cada 60 s si no.
#  - Defender, amenazas, firewall y ajustes de Windows; servicios y tareas programadas que no son de Microsoft: cada 10 min.
#  - Firmas digitales: en segundo plano, con caché por archivo (ruta + tamaño + fecha), para no repetirlas.
# Avisa (avisosExternos) si se apaga la protección, aparece una amenaza, un proceso sospechoso, un servicio o tarea nuevos
# o un programa nuevo que abre un puerto hacia la red.
param($estado, $raiz)
$ErrorActionPreference = 'SilentlyContinue'
function Ms($fecha) { if ($fecha) { [int64](([datetime]$fecha).ToUniversalTime() - [datetime]'1970-01-01').TotalMilliseconds } }
function Avisar($k, $texto) { $estado.avisosExternos.Enqueue(@{ k = $k; texto = $texto }) }
$CARPETA_WIN = $env:SystemRoot.ToLower()

# ---- firmas (caché en disco) ----
$archFirmas = Join-Path $raiz 'cache\firmas.json'
$firmas = @{}
if (Test-Path $archFirmas) { try { $j = ConvertFrom-Json ([IO.File]::ReadAllText($archFirmas)); foreach ($p in $j.PSObject.Properties) { $firmas[$p.Name] = $p.Value } } catch {} }
$firmasCambiadas = $false; $pendientes = New-Object System.Collections.Generic.Queue[string]; $enCola = @{}
function Clave-Archivo($ruta) { $f = Get-Item -LiteralPath $ruta -Force; if ($f) { "$($ruta.ToLower())|$($f.Length)|$($f.LastWriteTimeUtc.Ticks)" } }
function Firma($ruta) {
  # devuelve la firma si ya está en caché; si no, la pone en cola y devuelve $null (se mostrará como «comprobando»)
  if (-not $ruta -or -not [IO.File]::Exists($ruta)) { return $null }
  $k = Clave-Archivo $ruta; if (-not $k) { return $null }
  if ($firmas.ContainsKey($k)) { return $firmas[$k] }
  if (-not $enCola[$k]) { $enCola[$k] = $ruta; $pendientes.Enqueue($k) }
  $null
}
function Firmar-Pendientes([int]$ms) {
  $sw = [Diagnostics.Stopwatch]::StartNew()
  while ($pendientes.Count -and $sw.ElapsedMilliseconds -lt $ms) {
    $k = $pendientes.Dequeue(); $ruta = $enCola[$k]; $enCola.Remove($k)
    $s = Get-AuthenticodeSignature -LiteralPath $ruta
    $quien = $null
    if ($s.SignerCertificate) { $m = [regex]::Match($s.SignerCertificate.Subject, 'CN="?([^",]+)'); $quien = $(if ($m.Success) { $m.Groups[1].Value } else { $s.SignerCertificate.Subject }) }
    $firmas[$k] = [ordered]@{ e = "$($s.Status)"; q = $quien }
    $script:firmasCambiadas = $true
  }
  if ($firmasCambiadas -and -not $pendientes.Count) {
    # se quitan las de archivos que ya no existen o cambiaron (la clave lleva tamaño y fecha)
    if ($firmas.Count -gt 3000) { $firmas.Clear() }
    try { [IO.File]::WriteAllText("$archFirmas.tmp", (ConvertTo-Json -InputObject $firmas -Compress)); Move-Item "$archFirmas.tmp" $archFirmas -Force } catch {}
    $script:firmasCambiadas = $false
  }
}

# ---- señales de proceso raro ----
$SISTEMA = 'svchost.exe', 'lsass.exe', 'csrss.exe', 'winlogon.exe', 'services.exe', 'smss.exe', 'wininit.exe', 'explorer.exe', 'dwm.exe', 'conhost.exe', 'taskhostw.exe', 'spoolsv.exe', 'lsm.exe', 'rundll32.exe', 'dllhost.exe', 'sihost.exe', 'fontdrvhost.exe', 'ctfmon.exe'
function Senales($nombre, $ruta, $firma) {
  $s = New-Object System.Collections.Generic.List[string]; $grave = $false
  $r = "$ruta".ToLower()
  if ($ruta) {
    if ($SISTEMA -contains $nombre.ToLower() -and -not $r.StartsWith($CARPETA_WIN + '\')) { $s.Add('se llama como un proceso de Windows pero no está en la carpeta de Windows'); $grave = $true }
    if ($r -match '\\appdata\\local\\temp\\|\\windows\\temp\\') { $s.Add('se ejecuta desde una carpeta temporal') }
    elseif ($r -match '\\downloads\\|\\descargas\\') { $s.Add('se ejecuta desde Descargas') }
    elseif ($r -match '\\users\\public\\') { $s.Add('se ejecuta desde la carpeta Pública') }
    elseif ($r -match '\\appdata\\roaming\\[^\\]+\.exe$') { $s.Add('ejecutable suelto en AppData\Roaming') }
    if ($r -match '\\\$recycle\.bin\\') { $s.Add('se ejecuta desde la papelera'); $grave = $true }
  }
  if ($firma) {
    if ($firma.e -eq 'HashMismatch') { $s.Add('la firma no coincide: el archivo se modificó después de firmarlo'); $grave = $true }
    elseif ($firma.e -ne 'Valid') { $s.Add('sin firma digital') }
  }
  # un programa sin firma desde una carpeta rara es lo típico del malware
  if ($s.Count -ge 2) { $grave = $true }
  @{ lista = @($s); nivel = $(if ($grave) { 'mal' } elseif ($s.Count) { 'aviso' } else { '' }) }
}
function Es-Privada($ip) { "$ip" -match '^(127\.|10\.|192\.168\.|169\.254\.|172\.(1[6-9]|2\d|3[01])\.|0\.0\.0\.0$|::1?$|fe80:|f[cd][0-9a-f]{2}:)' }

# ---- visto (para avisar solo de lo nuevo) ----
$archVisto = Join-Path $raiz 'seguridad-visto.json'
$TIPOS = 'servicios', 'tareas', 'servidoresTcp', 'sospechosos', 'amenazas'
$visto = @{ servicios = @(); tareas = @(); servidoresTcp = @(); sospechosos = @(); amenazas = @(); primera = $true }
$sinBase = New-Object System.Collections.Generic.List[string]   # tipos que aún no tienen lista guardada: la primera vez solo se apuntan
if (Test-Path $archVisto) { try { $j = ConvertFrom-Json ([IO.File]::ReadAllText($archVisto)); foreach ($k in $TIPOS) { if ($j.PSObject.Properties[$k]) { $visto[$k] = @($j.$k) } else { $sinBase.Add($k) } }; $visto.primera = $false } catch {} }
function Guardar-Visto { try { $o = @{}; foreach ($k in $TIPOS) { $o[$k] = @($visto[$k] | Select-Object -Last 2000) }; [IO.File]::WriteAllText($archVisto, (ConvertTo-Json -InputObject $o -Compress)) } catch {} }
function Nuevos($tipo, $claves) {
  # devuelve las claves no vistas y las apunta; la primera vez solo apunta (no avisa de todo lo que ya había)
  $n = @($claves | Where-Object { $_ -and $visto[$tipo] -notcontains $_ })
  if ($n.Count) { $visto[$tipo] = @($visto[$tipo]) + $n; $script:vistoCambiado = $true }
  if ($visto.primera -or $sinBase.Remove($tipo)) { @() } else { $n }
}
$vistoCambiado = $false

# ---- lecturas ----
function Leer-Procesos {
  $procs = @(Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId, Name, ExecutablePath, CommandLine, CreationDate)
  $tcp = @(Get-NetTCPConnection); $udp = @(Get-NetUDPEndpoint)
  $porPid = @{}
  foreach ($c in $tcp) {
    $p = [int]$c.OwningProcess
    if ($c.State -eq 'Established' -and -not (Es-Privada $c.RemoteAddress)) {
      if (-not $porPid[$p]) { $porPid[$p] = New-Object System.Collections.Generic.List[string] }
      $porPid[$p].Add("$($c.RemoteAddress):$($c.RemotePort)")
    }
  }
  $escucha = New-Object System.Collections.Generic.List[object]
  foreach ($c in $tcp) { if ($c.State -eq 'Listen' -and "$($c.LocalAddress)" -notmatch '^(127\.|::1$)') { $escucha.Add(@{ proto = 'TCP'; dir = "$($c.LocalAddress)"; puerto = [int]$c.LocalPort; pid = [int]$c.OwningProcess }) } }
  foreach ($c in $udp) { if ("$($c.LocalAddress)" -notmatch '^(127\.|::1$)') { $escucha.Add(@{ proto = 'UDP'; dir = "$($c.LocalAddress)"; puerto = [int]$c.LocalPort; pid = [int]$c.OwningProcess }) } }
  $info = @{}
  $lista = foreach ($p in $procs) {
    $ruta = "$($p.ExecutablePath)" -replace '^\\\\\?\\', ''   # algunas rutas llegan como \\?\C:\...
    $f = Firma $ruta
    $sen = Senales "$($p.Name)" $ruta $f
    $o = [ordered]@{ pid = [int]$p.ProcessId; ppid = [int]$p.ParentProcessId; nombre = "$($p.Name)"; ruta = $ruta
      cmd = $(if ($p.CommandLine) { $c = "$($p.CommandLine)"; if ($c.Length -gt 300) { $c.Substring(0, 300) + '…' } else { $c } } else { '' })
      inicio = Ms $p.CreationDate; firma = $(if ($f) { $f.e } elseif ($ruta) { 'comprobando' } else { $null }); firmante = $(if ($f) { $f.q } else { $null })
      senales = $sen.lista; nivel = $sen.nivel; internet = $(if ($porPid[[int]$p.ProcessId]) { $porPid[[int]$p.ProcessId].Count } else { 0 })
      destinos = $(if ($porPid[[int]$p.ProcessId]) { @($porPid[[int]$p.ProcessId] | Group-Object | Sort-Object Count -Descending | Select-Object -First 6 | ForEach-Object { $_.Name }) } else { @() }) }
    $info[[int]$p.ProcessId] = $o
    $o
  }
  # puertos abiertos agrupados por programa y puerto (IPv4 e IPv6 juntos)
  $puertos = @($escucha | Group-Object { "$($_.proto)|$($_.puerto)|$($_.pid)" } | ForEach-Object {
      $e = $_.Group[0]; $pr = $info[$e.pid]
      $todas = @($_.Group | Where-Object { $_.dir -in '0.0.0.0', '::' }).Count -gt 0
      [ordered]@{ proto = $e.proto; puerto = $e.puerto; pid = $e.pid; nombre = $(if ($pr) { $pr.nombre } else { "PID $($e.pid)" }); ruta = $(if ($pr) { $pr.ruta } else { '' })
        firma = $(if ($pr) { $pr.firma } else { $null }); firmante = $(if ($pr) { $pr.firmante } else { $null }); todas = $todas; dirs = @($_.Group | ForEach-Object { $_.dir } | Select-Object -Unique) } } |
    Sort-Object { $_.proto }, { $_.puerto })
  @{ procesos = @($lista); puertos = $puertos }
}

function Leer-Defender {
  $m = Get-MpComputerStatus
  $amenazas = @(Get-MpThreatDetection | Sort-Object InitialDetectionTime -Descending | Select-Object -First 20)
  $nombres = @{}; foreach ($t in @(Get-MpThreat)) { $nombres["$($t.ThreatID)"] = @{ nombre = "$($t.ThreatName)"; grave = [int]$t.SeverityID } }
  $acciones = @{ 0 = 'desconocida'; 1 = 'limpiada'; 2 = 'en cuarentena'; 3 = 'eliminada'; 4 = 'permitida'; 5 = 'definida por el usuario'; 6 = 'sin acción'; 8 = 'bloqueada'; 9 = 'bloqueada'; 10 = 'bloqueada' }
  $otros = @(Get-CimInstance -Namespace root/SecurityCenter2 -ClassName AntiVirusProduct | ForEach-Object { "$($_.displayName)" } | Where-Object { $_ -notmatch 'Defender' })
  [ordered]@{ ok = [bool]$m; servicio = [bool]$m.AMServiceEnabled; antivirus = [bool]$m.AntivirusEnabled; tiempoReal = [bool]$m.RealTimeProtectionEnabled
    comportamiento = [bool]$m.BehaviorMonitorEnabled; descargas = [bool]$m.IoavProtectionEnabled; red = [bool]$m.NISEnabled; antimanipulacion = [bool]$m.IsTamperProtected
    modo = "$($m.AMRunningMode)"; firmas = Ms $m.AntivirusSignatureLastUpdated; firmasVersion = "$($m.AntivirusSignatureVersion)"
    rapido = Ms $m.QuickScanEndTime; completo = Ms $m.FullScanEndTime; otrosAntivirus = $otros
    amenazas = @($amenazas | ForEach-Object { $n = $nombres["$($_.ThreatID)"]
        [ordered]@{ id = "$($_.DetectionID)"; t = Ms $_.InitialDetectionTime; nombre = $(if ($n) { $n.nombre } else { "Amenaza $($_.ThreatID)" }); grave = $(if ($n) { $n.grave } else { 0 })
          accion = $acciones[[int]$_.CleaningActionID]; ok = [bool]$_.ActionSuccess; recursos = @($_.Resources | Select-Object -First 3 | ForEach-Object { "$_" -replace '^[a-z]+:_', '' }) } }) }
}

function Leer-Windows {
  $o = [ordered]@{}
  $o.firewall = @(Get-NetFirewallProfile | ForEach-Object { [ordered]@{ perfil = "$($_.Name)"; activo = "$($_.Enabled)" -eq 'True' } })
  $red = Get-NetConnectionProfile | Select-Object -First 1
  $o.redPerfil = "$($red.NetworkCategory)"
  $pol = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System'
  $o.uac = [int]$pol.EnableLUA -eq 1; $o.uacNivel = [int]$pol.ConsentPromptBehaviorAdmin
  $sb = $null; try { $sb = Confirm-SecureBootUEFI } catch {}; $o.arranqueSeguro = $sb
  # modo de arranque: 2 = UEFI; si no se puede leer, un disco de arranque GPT también lo indica
  $fw = (Get-ItemProperty 'HKLM:\System\CurrentControlSet\Control').PEFirmwareType
  $o.uefi = $(if ($fw) { [int]$fw -eq 2 } else { "$((Get-Disk | Where-Object IsBoot | Select-Object -First 1).PartitionStyle)" -eq 'GPT' })
  $tpm = Get-Tpm; $o.tpm = $(if ($tpm) { [bool]$tpm.TpmReady } else { $null })
  $bl = Get-BitLockerVolume -MountPoint $env:SystemDrive; $o.bitlocker = $(if ($bl) { "$($bl.ProtectionStatus)" -eq 'On' } else { $null })
  $o.escritorioRemoto = [int](Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server').fDenyTSConnections -eq 0
  $o.asistenciaRemota = [int](Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Remote Assistance').fAllowToGetHelp -eq 1
  $o.smb1 = [bool](Get-SmbServerConfiguration).EnableSMB1Protocol
  $ss = Get-ItemProperty 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\System'
  $o.smartScreen = $(if ($ss -and $null -ne $ss.PSObject.Properties['EnableSmartScreen']) { [int]$ss.EnableSmartScreen -eq 1 } else { "$((Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer').SmartScreenEnabled)" -ne 'Off' })
  $o.inicioAutomatico = "$((Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon').AutoAdminLogon)" -eq '1'
  $usuarios = @(Get-LocalUser)
  $o.invitado = [bool]($usuarios | Where-Object { $_.SID -like '*-501' -and $_.Enabled })
  $o.adminIntegrado = [bool]($usuarios | Where-Object { $_.SID -like '*-500' -and $_.Enabled })
  $o.administradores = @(Get-LocalGroupMember -SID S-1-5-32-544 | ForEach-Object { $n = "$($_.Name)" -replace '^.*\\', ''; $u = $usuarios | Where-Object { $_.Name -eq $n }
      [ordered]@{ nombre = $n; activo = $(if ($u) { [bool]$u.Enabled } else { $true }); sinClave = $(if ($u) { -not $u.PasswordRequired } else { $false }) } })
  $hf = @(Get-HotFix | Where-Object { $_.Description -eq 'Security Update' -and $_.InstalledOn } | Sort-Object InstalledOn -Descending | Select-Object -First 1)
  $o.ultimoParche = $(if ($hf.Count) { Ms $hf[0].InstalledOn }); $o.ultimoParcheId = $(if ($hf.Count) { "$($hf[0].HotFixID)" })
  $o
}

function Leer-Servicios {
  @(Get-CimInstance Win32_Service | ForEach-Object {
      $cmd = "$($_.PathName)"; $ruta = $null
      if ($cmd -match '^"([^"]+)"') { $ruta = $Matches[1] } elseif ($cmd -match '^(\S+?\.exe)') { $ruta = $Matches[1] } else { $ruta = $cmd }
      $ruta = [Environment]::ExpandEnvironmentVariables($ruta)
      if ($ruta.ToLower().StartsWith($CARPETA_WIN + '\') -and $ruta -notmatch '\\temp\\') { return }   # los de Windows no se listan
      $f = Firma $ruta
      if ($f -and $f.e -eq 'Valid' -and $f.q -match '^Microsoft (Windows|Corporation)') { return }
      [ordered]@{ nombre = "$($_.Name)"; titulo = "$($_.DisplayName)"; estado = "$($_.State)"; inicio = "$($_.StartMode)"; ruta = $ruta; existe = [IO.File]::Exists($ruta)
        firma = $(if ($f) { $f.e } elseif ([IO.File]::Exists($ruta)) { 'comprobando' } else { $null }); firmante = $(if ($f) { $f.q } else { $null }); nivel = (Senales ([IO.Path]::GetFileName($ruta)) $ruta $f).nivel }
    } | Sort-Object { $_.estado -ne 'Running' }, titulo)
}

function Leer-Tareas {
  @(Get-ScheduledTask | Where-Object { $_.TaskPath -notlike '\Microsoft\*' } | ForEach-Object {
      $t = $_; $a = @($t.Actions)[0]; $ruta = $null; $argumentos = ''
      if ($a -and $a.Execute) { $ruta = [Environment]::ExpandEnvironmentVariables("$($a.Execute)".Trim('"')); $argumentos = "$($a.Arguments)" }
      $f = $(if ($ruta -and (Test-Path -LiteralPath $ruta)) { Firma $ruta } else { $null })
      $disp = @($t.Triggers | ForEach-Object { switch -Regex ($_.CimClass.CimClassName) { 'Logon' { 'al iniciar sesión' } 'Boot' { 'al encender' } 'Daily' { 'cada día' } 'Weekly' { 'cada semana' } 'Time' { 'a una hora' } 'Idle' { 'en reposo' } 'Event' { 'con un evento' } default { 'otro' } } } | Select-Object -Unique)
      [ordered]@{ nombre = "$($t.TaskName)"; carpeta = "$($t.TaskPath)"; estado = "$($t.State)"; autor = "$($t.Author)"; ruta = $ruta
        args = $(if ($argumentos.Length -gt 200) { $argumentos.Substring(0, 200) + '…' } else { $argumentos }); cuando = @($disp)
        firma = $(if ($f) { $f.e } elseif ($ruta) { 'comprobando' } else { $null }); firmante = $(if ($f) { $f.q } else { $null })
        nivel = $(if ($ruta) { (Senales ([IO.Path]::GetFileName($ruta)) $ruta $f).nivel } else { '' }) }
    } | Sort-Object { $_.estado -eq 'Disabled' }, nombre)
}

# ---- vigilancia del análisis en curso ----
# Defender no publica su avance: se mide lo que lee del disco y la CPU que gasta su proceso (MsMpEng) y, en el completo,
# se compara lo leído con lo ocupado en los discos (estimación). Los análisis lanzados desde Seguridad de Windows se
# detectan por su registro de eventos (1000 empieza, 1001 termina, 1002 cancelado).
$LOG_DEF = 'Microsoft-Windows-Windows Defender/Operational'
$vig = $null; $tEventos = [datetime]::MinValue; $historialAnalisis = @()
function Muestra-MsMpEng {
  $m = Get-CimInstance Win32_Process -Filter "Name='MsMpEng.exe'" -Property ReadTransferCount, KernelModeTime, UserModeTime
  if ($m) { @{ t = Get-Date; leido = [double]$m.ReadTransferCount; cpu = [double]$m.KernelModeTime + [double]$m.UserModeTime } }
}
function Empezar-Vigilancia($tipo, $desde) {
  $usado = $(if ($tipo -match 'completo') { ((Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3') | ForEach-Object { [double]$_.Size - [double]$_.FreeSpace } | Measure-Object -Sum).Sum } else { 0 })
  $m = Muestra-MsMpEng
  $script:vig = @{ tipo = $tipo; desde = $desde; inicio = $m; ant = $m; serie = New-Object System.Collections.Generic.List[object]; usado = $usado; amenazas = @(); tAmenazas = [datetime]::MinValue; mbps = 0; cpu = 0 }
}
function Medir-Vigilancia {
  $v = $vig; if (-not $v) { return }
  $m = Muestra-MsMpEng; if (-not $m -or -not $v.ant) { $v.ant = $m; return }
  $dt = ($m.t - $v.ant.t).TotalSeconds; if ($dt -lt 1.5) { return }
  $v.mbps = [math]::Round([math]::Max(0, $m.leido - $v.ant.leido) / 1MB / $dt, 1)
  $v.cpu = [math]::Round([math]::Max(0, $m.cpu - $v.ant.cpu) / 1e7 / $dt / [Environment]::ProcessorCount * 100, 1)
  $v.ant = $m; $v.leido = [math]::Max(0, $m.leido - $v.inicio.leido)
  $seg = [int](((Ms $m.t) - $v.desde) / 1000)   # aparte: la coma se aplicaría antes que la división
  $v.serie.Add(@($seg, $v.mbps, $v.cpu))
  if ($v.serie.Count -gt 1800) { $l = New-Object System.Collections.Generic.List[object]; for ($i = 0; $i -lt $v.serie.Count; $i += 2) { $l.Add($v.serie[$i]) }; $v.serie = $l }   # análisis largos: la mitad de puntos
  if (((Get-Date) - $v.tAmenazas).TotalSeconds -ge 15) {
    $v.tAmenazas = Get-Date; $desde = [DateTimeOffset]::FromUnixTimeMilliseconds($v.desde).LocalDateTime
    $v.amenazas = @(Get-MpThreatDetection | Where-Object { $_.InitialDetectionTime -ge $desde } | ForEach-Object { [ordered]@{ t = Ms $_.InitialDetectionTime; recursos = @($_.Resources | Select-Object -First 2 | ForEach-Object { "$_" -replace '^[a-z]+:_', '' }) } })
  }
}
function Json-Vigilancia {
  $v = $vig; if (-not $v) { return $null }
  # aparte del literal: PowerShell 5.1 no compila bien una asignación dentro de él
  $est = $null; if ([double]$v.usado -gt 0) { $est = [int](100 * [double]$v.leido / [double]$v.usado); if ($est -gt 99) { $est = 99 } }
  [ordered]@{ tipo = $v.tipo; desde = $v.desde; mbps = $v.mbps; cpu = $v.cpu; leidoGB = [math]::Round([double]$v.leido / 1GB, 2); usadoGB = [math]::Round([double]$v.usado / 1GB)
    estimacion = $est; serie = $v.serie.ToArray(); amenazas = @($v.amenazas) }
}
# análisis según el registro de Defender: el último empezado sin terminar (lanzado desde aquí o desde Seguridad de Windows) y los terminados
function Leer-Eventos {
  $ev = @(Get-WinEvent -FilterHashtable @{ LogName = $LOG_DEF; Id = 1000, 1001, 1002 } -MaxEvents 40)
  $fin = @{}; foreach ($e in $ev) { if ($e.Id -ne 1000) { $fin["$($e.Properties[2].Value)"] = $e } }
  $activo = $ev | Where-Object { $_.Id -eq 1000 -and -not $fin["$($_.Properties[2].Value)"] -and ((Get-Date) - $_.TimeCreated).TotalHours -lt 24 } | Select-Object -First 1
  $script:historialAnalisis = @($ev | Where-Object { $_.Id -ne 1000 } | Select-Object -First 10 | ForEach-Object {
      $d = $(if ($_.Id -eq 1001) { [int]$_.Properties[10].Value * 3600 + [int]$_.Properties[11].Value * 60 + [int]$_.Properties[12].Value } else { $null })
      [ordered]@{ t = Ms $_.TimeCreated; tipo = "$($_.Properties[6].Value)"; ok = $_.Id -eq 1001; durS = $d } })
  $activo
}

# ---- bucle ----
$def = $null; $win = $null; $serv = @(); $tareas = @(); $pr = $null
$tLento = [datetime]::MinValue; $tProc = [datetime]::MinValue; $analisis = $null; $procAnalisis = $null; $ultimoAnalisis = $null
while ($estado.seguir) {
  $t0 = Get-Date
  $mirando = ((Ms $t0) - [int64]$estado.segVista) -lt 20000
  try {
    $p = $null
    while ($estado.segPedidos.TryDequeue([ref]$p)) {
      $mp = Join-Path $env:ProgramFiles 'Windows Defender\MpCmdRun.exe'
      switch ($p.tipo) {
        'rapido' { if (-not $analisis -and -not $vig -and -not (Leer-Eventos)) { $procAnalisis = Start-Process $mp -ArgumentList '-Scan', '-ScanType', '1' -WindowStyle Hidden -PassThru; $analisis = @{ tipo = 'rápido'; desde = Ms $t0 }; Empezar-Vigilancia 'Examen rápido' (Ms $t0) } }
        'completo' { if (-not $analisis -and -not $vig -and -not (Leer-Eventos)) { $procAnalisis = Start-Process $mp -ArgumentList '-Scan', '-ScanType', '2' -WindowStyle Hidden -PassThru; $analisis = @{ tipo = 'completo'; desde = Ms $t0 }; Empezar-Vigilancia 'Examen completo' (Ms $t0) } }
        'cancelar' { if (($analisis -and $analisis.tipo -ne 'firmas') -or $vig) { Start-Process $mp -ArgumentList '-Scan', '-Cancel' -WindowStyle Hidden -Wait; if ($analisis) { $analisis.cancelado = $true } } }
        'firmas' { if (-not $analisis) { $procAnalisis = Start-Process $mp -ArgumentList '-SignatureUpdate' -WindowStyle Hidden -PassThru; $analisis = @{ tipo = 'firmas'; desde = Ms $t0; version = $(if ($def) { $def.firmasVersion }) } } }
        'archivo' {
          $x = $(if ($pr -and [int]$p.pid -gt 0) { $pr.procesos | Where-Object { $_.pid -eq [int]$p.pid } | Select-Object -First 1 })
          if ($x -and $x.ruta -and -not $analisis -and -not $vig -and -not (Leer-Eventos)) { $procAnalisis = Start-Process $mp -ArgumentList '-Scan', '-ScanType', '3', '-File', ('"' + $x.ruta + '"'), '-DisableRemediation' -WindowStyle Hidden -PassThru; $analisis = @{ tipo = "archivo $($x.nombre)"; desde = Ms $t0 } }
        }
        'mostrar' {
          $x = $(if ($pr -and [int]$p.pid -gt 0) { $pr.procesos | Where-Object { $_.pid -eq [int]$p.pid } | Select-Object -First 1 })
          $r = $(if ($x) { $x.ruta } else { "$($p.ruta)" })
          # solo rutas que el propio hilo ha listado (procesos, servicios o tareas): nada que venga sin comprobar de la página
          $conocida = $r -and (($pr -and @($pr.procesos | Where-Object { $_.ruta -eq $r }).Count) -or @($serv | Where-Object { $_.ruta -eq $r }).Count -or @($tareas | Where-Object { $_.ruta -eq $r }).Count)
          if ($conocida -and (Test-Path -LiteralPath $r)) { Start-Process explorer.exe -ArgumentList "/select,`"$r`"" }
        }
      }
      $tLento = [datetime]::MinValue
    }
    if (($t0 - $tEventos).TotalSeconds -ge $(if ($vig -or $mirando) { 5 } else { 15 })) {
      $tEventos = $t0; $act = Leer-Eventos
      if ($act -and -not $vig) { Empezar-Vigilancia "$($act.Properties[6].Value)" (Ms $act.TimeCreated) }
      if (-not $act -and $vig -and -not $procAnalisis) {
        # análisis externo terminado: el resultado sale del registro
        $h = $historialAnalisis | Select-Object -First 1
        $ultimoAnalisis = @{ t = Ms (Get-Date); texto = $(if ($h -and $h.ok) { "$($h.tipo) terminado." } else { "$($vig.tipo) cancelado o interrumpido." }); mal = $false }
        $vig = $null; $tLento = [datetime]::MinValue
      }
    }
    if ($vig -and $t0.Second % 2 -eq 0) { Medir-Vigilancia }
    # el análisis o la actualización termina cuando acaba MpCmdRun (no por la fecha: si las firmas ya eran las últimas no cambia)
    if ($analisis -and $procAnalisis -and $procAnalisis.HasExited) {
      $cod = $procAnalisis.ExitCode; $def = Leer-Defender
      $texto = switch -Regex ($analisis.tipo) {
        '^firmas' { if ($cod -ne 0) { "No se pudieron actualizar las firmas (código $cod)." } elseif ($def.firmasVersion -ne $analisis.version) { "Firmas actualizadas a la versión $($def.firmasVersion)." } else { "Las firmas ya eran las últimas ($($def.firmasVersion))." } }
        { $analisis.cancelado } { 'Análisis cancelado.'; break }
        '^completo' { if ($cod -eq 0) { 'Análisis completo terminado: no ha encontrado nada.' } elseif ($cod -eq 2) { 'Análisis completo terminado: ha encontrado amenazas (mira «Amenazas detectadas»).' } else { "El análisis completo terminó con el código $cod." } }
        '^r' { if ($cod -eq 0) { 'Análisis rápido terminado: no ha encontrado nada.' } elseif ($cod -eq 2) { 'Análisis rápido terminado: ha encontrado amenazas (mira «Amenazas detectadas»).' } else { "El análisis rápido terminó con el código $cod." } }
        default { if ($cod -eq 0) { "Análisis de $($analisis.tipo -replace '^archivo ', ''): limpio." } elseif ($cod -eq 2) { "Análisis de $($analisis.tipo -replace '^archivo ', ''): ha encontrado una amenaza. Defender no lo ha tocado: si no lo reconoces, bórralo o ponlo en cuarentena desde Seguridad de Windows." } else { "El análisis terminó con el código $cod." } }
      }
      $ultimoAnalisis = @{ t = Ms (Get-Date); texto = $texto; mal = ($cod -ne 0) }
      $analisis = $null; $procAnalisis = $null; $vig = $null; $tEventos = [datetime]::MinValue; $tLento = [datetime]::MinValue
    }
    if (($t0 - $tLento).TotalMinutes -ge 10 -or ($analisis -and ($t0 - $tLento).TotalSeconds -ge 20)) {
      $tLento = $t0
      $def = Leer-Defender; $win = Leer-Windows; $serv = Leer-Servicios; $tareas = Leer-Tareas
      if ($analisis -and ((Ms $t0) - $analisis.desde -gt $(if ($analisis.tipo -eq 'completo') { 12 * 3600000 } else { 3600000 }) -or ($analisis.tipo -eq 'rápido' -and $def.rapido -gt $analisis.desde) -or ($analisis.tipo -eq 'firmas' -and $def.firmas -gt $analisis.desde))) { $analisis = $null }
      # avisos
      if ($def.ok) {
        if (-not $def.tiempoReal -and -not $def.otrosAntivirus.Count) { Avisar 'segTiempoReal' 'Seguridad: la protección en tiempo real de Defender está desactivada.' }
        foreach ($a in (Nuevos 'amenazas' @($def.amenazas | ForEach-Object { $_.id }))) { $x = $def.amenazas | Where-Object { $_.id -eq $a } | Select-Object -First 1; Avisar "segAmenaza$a" "Defender ha detectado $($x.nombre) ($($x.accion))." }
      }
      foreach ($f in @($win.firewall | Where-Object { -not $_.activo })) { Avisar "segFirewall$($f.perfil)" "Seguridad: el firewall está desactivado en el perfil $($f.perfil)." }
      foreach ($n in (Nuevos 'servicios' @($serv | ForEach-Object { $_.nombre }))) { $x = $serv | Where-Object { $_.nombre -eq $n } | Select-Object -First 1; Avisar "segServicio$n" "Seguridad: servicio nuevo instalado: $($x.titulo) ($($x.ruta))." }
      foreach ($n in (Nuevos 'tareas' @($tareas | ForEach-Object { $_.carpeta + $_.nombre }))) { Avisar "segTarea$n" "Seguridad: tarea programada nueva: $n." }
    }
    if (($t0 - $tProc).TotalSeconds -ge $(if ($mirando) { 15 } else { 60 })) {
      $tProc = $t0; $pr = Leer-Procesos
      foreach ($n in (Nuevos 'sospechosos' @($pr.procesos | Where-Object { $_.nivel -eq 'mal' } | ForEach-Object { $_.ruta.ToLower() }))) { $x = $pr.procesos | Where-Object { $_.ruta.ToLower() -eq $n } | Select-Object -First 1; Avisar "segSospechoso" "Seguridad: proceso sospechoso $($x.nombre): $($x.senales -join '; ') ($($x.ruta))." }
      # por programa y solo TCP (servidores de verdad): los UDP de navegadores, Discord o NVIDIA cambian a cada rato y son normales
      foreach ($n in (Nuevos 'servidoresTcp' @($pr.puertos | Where-Object { $_.proto -eq 'TCP' -and $_.ruta -and -not $_.ruta.ToLower().StartsWith($CARPETA_WIN + '\') } | ForEach-Object { $_.ruta.ToLower() } | Select-Object -Unique))) { Avisar 'segPuerto' "Seguridad: un programa que no lo hacía antes espera conexiones de la red: $n." }
      # la primera vez solo se apunta lo que ya había, cuando ya están todas las firmas (si no, avisaría de todo)
      if ($visto.primera -and -not $pendientes.Count -and $def) { $visto.primera = $false; $vistoCambiado = $true }
    }
    if ($vistoCambiado) { Guardar-Visto; $vistoCambiado = $false }
    Firmar-Pendientes $(if ($mirando) { 3000 } else { 1500 })
    # solo se publica cuando hay algo nuevo (durante un análisis, siempre)
    $firmaPub = "$($tProc.Ticks) $($tLento.Ticks) $($tEventos.Ticks) $($pendientes.Count) $($ultimoAnalisis.t) $($analisis.desde)"
    if ($vig -or $analisis -or $firmaPub -ne $firmaAnt) {
    $firmaAnt = $firmaPub
    $o = [ordered]@{ t = Ms $t0; defender = $def; windows = $win; servicios = $serv; tareas = $tareas
      procesos = $(if ($pr) { $pr.procesos } else { @() }); puertos = $(if ($pr) { $pr.puertos } else { @() }); firmasPendientes = $pendientes.Count; analisis = $analisis; ultimoAnalisis = $ultimoAnalisis; vigilancia = (Json-Vigilancia); historialAnalisis = $historialAnalisis; error = $estado.segError }
    $estado.segJson = ConvertTo-Json -InputObject $o -Depth 5 -Compress
    $estado.segResumen = [ordered]@{ sospechosos = @($pr.procesos | Where-Object { $_.nivel -eq 'mal' }).Count
      proteccion = $(if ($def) { $def.tiempoReal -or $def.otrosAntivirus.Count } else { $null }); firewall = $(if ($win) { -not @($win.firewall | Where-Object { -not $_.activo }).Count } else { $null }) }
    if ($def -and $pr -and -not $pendientes.Count -and -not $listo) { $listo = $true; $estado.listos.Enqueue("seguridad") }
    }
  } catch { $estado.segError = "$_ (línea $($_.InvocationInfo.ScriptLineNumber))" }
  $resto = 1000 - ((Get-Date) - $t0).TotalMilliseconds
  if ($resto -gt 0) { Start-Sleep -Milliseconds ([int]$resto) }
}
