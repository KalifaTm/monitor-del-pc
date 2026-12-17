# Hilo de la sección Limpieza: mide lo que se puede borrar sin riesgo y lo borra cuando la página
# lo pide (con la clave). Las rutas están fijas aquí: la página solo manda los id de las categorías.
# Borrar usa Limpieza.cs, que nunca sigue enlaces ni uniones y se salta los archivos en uso.
param($estado, $raiz)
$ErrorActionPreference = 'SilentlyContinue'
function Ms($fecha) { [int64](($fecha.ToUniversalTime() - [datetime]'1970-01-01').TotalMilliseconds) }

$L = $env:LOCALAPPDATA; $PD = $env:ProgramData; $W = $env:windir
$unidades = @([IO.DriveInfo]::GetDrives() | Where-Object { $_.DriveType -eq 'Fixed' -and $_.IsReady } | ForEach-Object { $_.RootDirectory.FullName })

# edad = solo archivos con más de N horas sin cambiar (lo reciente puede estar en uso)
$CATS = @(
  [ordered]@{ id = 'tempUsuario'; nombre = 'Temporales de tus programas'; detalle = $env:TEMP; marcada = $true
    aviso = 'Solo lo creado y modificado hace más de 7 días. Los documentos, fotos, vídeos, zips y proyectos que haya dentro no se tocan.'; rutas = @(@{ r = $env:TEMP; edad = 168; respetar = $true }) }
  [ordered]@{ id = 'tempWindows'; nombre = 'Temporales de Windows'; detalle = "$W\Temp"; marcada = $true
    aviso = 'Solo lo creado y modificado hace más de 7 días. Los documentos, fotos, vídeos, zips y proyectos que haya dentro no se tocan.'; rutas = @(@{ r = "$W\Temp"; edad = 168; respetar = $true }) }
  [ordered]@{ id = 'informes'; nombre = 'Informes de errores y volcados de programas'; detalle = 'WER y CrashDumps'; marcada = $true
    aviso = 'Informes que Windows guarda cuando un programa se cierra solo. Salud de Windows sigue viendo los sucesos.'
    rutas = @(@{ r = "$PD\Microsoft\Windows\WER\ReportArchive"; edad = 0 }, @{ r = "$PD\Microsoft\Windows\WER\ReportQueue"; edad = 0 }, @{ r = "$L\CrashDumps"; edad = 0 }) }
  [ordered]@{ id = 'windowsUpdate'; nombre = 'Descargas de Windows Update'; detalle = "$W\SoftwareDistribution\Download"; marcada = $true
    aviso = 'Instaladores de actualizaciones ya descargados. Si hay una actualización a medias, Windows la vuelve a bajar.'; rutas = @(@{ r = "$W\SoftwareDistribution\Download"; edad = 72 }) }
  [ordered]@{ id = 'entrega'; nombre = 'Caché de Optimización de distribución'; detalle = 'actualizaciones compartidas con otros PC'; marcada = $true
    aviso = 'Copias de actualizaciones que Windows comparte por la red. Se vuelve a crear sola.'
    rutas = @(@{ r = "$W\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache"; edad = 0 }); especial = 'entrega' }
  [ordered]@{ id = 'nvidiaInstaladores'; nombre = 'Instaladores viejos de NVIDIA'; detalle = 'drivers ya instalados'; marcada = $true
    aviso = 'Copias de los instaladores de drivers que ya se instalaron.'; rutas = @(@{ r = "$PD\NVIDIA Corporation\Downloader"; edad = 0 }, @{ r = 'C:\NVIDIA'; edad = 0 }) }
  [ordered]@{ id = 'sombreadores'; nombre = 'Caché de sombreadores (NVIDIA y DirectX)'; detalle = 'DXCache, GLCache, NV_Cache, D3DSCache'; marcada = $false
    aviso = 'Los juegos vuelven a compilar los sombreadores: las primeras partidas después tendrán tirones. Solo merece la pena si un juego va raro tras actualizar el driver.'
    rutas = @(@{ r = "$L\NVIDIA\DXCache"; edad = 0 }, @{ r = "$L\NVIDIA\GLCache"; edad = 0 }, @{ r = "$PD\NVIDIA Corporation\NV_Cache"; edad = 0 }, @{ r = "$L\D3DSCache"; edad = 0 }) }
  [ordered]@{ id = 'volcadoMemoria'; nombre = 'Volcado de memoria del último pantallazo'; detalle = "$W\MEMORY.DMP"; marcada = $false
    aviso = 'Sirve para averiguar qué driver causó un pantallazo azul. Bórralo solo si ya no lo necesitas (los minivolcados de Minidump no se tocan).'
    archivo = "$W\MEMORY.DMP" }
  [ordered]@{ id = 'papelera'; nombre = 'Papelera de reciclaje'; detalle = "$($unidades.Count) unidades"; marcada = $false
    aviso = 'Lo que borres de aquí ya no se puede recuperar, tampoco lo que hayas mandado desde Duplicados o Qué ocupa sitio. Ábrela antes y mira lo que hay.'; especial = 'papelera' }
)

function Medir-Categoria($c) {
  $b = 0L; $n = 0L; $hay = $false
  if ($c.especial -eq 'papelera') { $x = [Papelera]::Contenido(); return @{ bytes = $x[0]; archivos = $x[1]; existe = $true } }
  if ($c.archivo) { if (Test-Path -LiteralPath $c.archivo) { $hay = $true; $b = (Get-Item -LiteralPath $c.archivo -Force).Length; $n = 1 } }
  foreach ($r in $c.rutas) { if (Test-Path -LiteralPath $r.r) { $hay = $true; $m = [Limpiador]::Medir($r.r, $r.edad, [bool]$r.respetar); $b += $m[0]; $n += $m[1] } }
  @{ bytes = $b; archivos = $n; existe = $hay }
}
$medidas = @{}; $ultimo = $null; $ocupado = $null
# lo medido hace menos de 6 h sigue valiendo: no se vuelven a recorrer las carpetas hasta que se pida
$prev = $null; try { $prev = ConvertFrom-Json $estado.limpiezaPrevio } catch {}
if ($prev -and $prev.medido -and (Ms (Get-Date)) - [int64]$prev.medido -lt 21600000) {
  foreach ($c in @($prev.cats)) { if ($null -ne $c.bytes) { $medidas[$c.id] = @{ bytes = [int64]$c.bytes; archivos = [int64]$c.archivos; existe = [bool]$c.existe } } }
  $estado.limpiezaMedido = [int64]$prev.medido
} else { $prev = $null }
function Publicar {
  $lista = foreach ($c in $CATS) {
    $m = $medidas[$c.id]
    [ordered]@{ id = $c.id; nombre = $c.nombre; detalle = $c.detalle; aviso = $c.aviso; marcada = $c.marcada
      bytes = $(if ($m) { $m.bytes } else { $null }); archivos = $(if ($m) { $m.archivos } else { $null }); existe = $(if ($m) { $m.existe } else { $true }) }
  }
  $estado.limpiezaJson = ConvertTo-Json -InputObject ([ordered]@{ ocupado = $ocupado; medido = $estado.limpiezaMedido; cats = @($lista); ultimo = $ultimo; admin = [bool]$estado.admin }) -Depth 5 -Compress
}
function Medir-Todo {
  $script:ocupado = 'midiendo'; Publicar
  foreach ($c in $CATS) { $medidas[$c.id] = Medir-Categoria $c; Publicar }
  $estado.limpiezaMedido = Ms (Get-Date); $script:ocupado = $null; Publicar
}
function Limpiar($ids) {
  $script:ocupado = 'limpiando'; Publicar
  $res = [ordered]@{ t = 0; liberado = 0L; borrados = 0L; fallidos = 0L; detalle = @() }
  foreach ($c in $CATS) {
    if ($ids -notcontains $c.id) { continue }
    $antes = Medir-Categoria $c; $lib = 0L; $ok = 0L; $mal = 0L
    if ($c.especial -eq 'papelera') { try { Clear-RecycleBin -Force -ErrorAction Stop } catch {} }
    if ($c.especial -eq 'entrega' -and (Get-Command Delete-DeliveryOptimizationCache -ErrorAction SilentlyContinue)) { try { Delete-DeliveryOptimizationCache -Force -ErrorAction Stop } catch {} }
    if ($c.archivo -and (Test-Path -LiteralPath $c.archivo)) { try { Remove-Item -LiteralPath $c.archivo -Force -ErrorAction Stop; $ok++ } catch { $mal++ } }
    foreach ($r in $c.rutas) { if (Test-Path -LiteralPath $r.r) { $x = [Limpiador]::Borrar($r.r, $r.edad, [bool]$r.respetar); $ok += $x[1]; $mal += $x[2] } }
    $despues = Medir-Categoria $c; $medidas[$c.id] = $despues
    $lib = [math]::Max(0, $antes.bytes - $despues.bytes)
    $res.liberado += $lib; $res.borrados += $ok; $res.fallidos += $mal
    $res.detalle += , ([ordered]@{ id = $c.id; nombre = $c.nombre; liberado = $lib; quedan = $despues.bytes; fallidos = $mal })
  }
  $res.t = Ms (Get-Date); $script:ultimo = $res
  $script:ocupado = $null; Publicar
}

if ($prev) { Publicar } else { Publicar; Medir-Todo }
while ($estado.seguir) {
  $p = $null
  if ($estado.limpiezaPedidos.TryDequeue([ref]$p)) {
    try {
      switch ($p.tipo) {
        'medir' { Medir-Todo }
        'limpiar' { Limpiar @($p.ids) }
      }
    } catch { $estado.limpiezaError = "$_"; $ocupado = $null; Publicar }
  } else { Start-Sleep -Milliseconds 300 }
}
