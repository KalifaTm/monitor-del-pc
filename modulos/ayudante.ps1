# El ayudante del Monitor del PC: lo lanza MonitorPC.exe cuando se abre una sección que lo necesita (o en su ronda de
# vigilancia) y se cierra solo después. Cada módulo corre en su propio hilo y deja sus datos en $estado; Puente.cs los manda.
param([string]$Raiz, [string]$Datos)
$ErrorActionPreference = 'Stop'
# Unsafe: si el zip se descargó de internet, Windows marca los archivos y LoadFrom a secas se niega a cargarlo
[void][Reflection.Assembly]::UnsafeLoadFrom((Join-Path $Raiz "MonitorPC.exe"))
function Cola { New-Object 'System.Collections.Concurrent.ConcurrentQueue[object]' }
$estado = [hashtable]::Synchronized(@{
    seguir = $true; admin = $false; discoNombre = @{}; puerta = $null; juegoNombre = $null; saludDiscos = $null; cacheDir = (Join-Path $Datos 'cache'); herramientas = (Join-Path $Raiz 'herramientas'); modulos = $PSScriptRoot; alertasAntena = $null
    limpiezaJson = $null; limpiezaPedidos = (Cola); limpiezaMedido = $null; limpiezaPrevio = $null
    espJson = $null; espGrandes = $null; espDup = $null; espVacias = $null; espRegistro = $null; espObj = $null; espPedidos = (Cola)
    discosJson = $null; smartctl = $null; discosCancelar = $false; discosPedidos = (Cola)
    actJson = $null; actT = $null; actPedir = $false; actPendientes = $null; actOcupado = $false
    segJson = $null; segResumen = $null; segVista = 0; segError = $null; segPedidos = (Cola)
    conexJson = $null; conexResumen = $null; conexVista = 0; conexPedidos = (Cola)
    optJson = $null; optResumen = $null; optPedir = $false; optError = $null; optPedidos = (Cola); medOpt = $null
    smartJson = $null; smartT = $null; smartNivel = $null; sucesosJson = $null; sucesosNivel = $null; sucesosT = $null; sucesosResumen = $null; sucesosPedir = $false; info = $null
    avisosExternos = (Cola); listos = (Cola)
  })
$puente = New-Object Puente $estado
# dos ayudantes nunca trabajan a la vez con los mismos datos: si el anterior aún está acabando de mover un archivo, se le espera
$md5 = [Security.Cryptography.MD5]::Create(); $h = [BitConverter]::ToString($md5.ComputeHash([Text.Encoding]::UTF8.GetBytes($Datos.ToLower()))).Replace('-', '')
$turno = New-Object Threading.Mutex $false, "Local\MonitorPC-ayudante-$h"
$mio = $false
while (-not $mio -and -not $puente.Fin) { try { $mio = $turno.WaitOne(500) } catch [Threading.AbandonedMutexException] { $mio = $true } }
if (-not $mio) { exit 0 }
. (Join-Path $PSScriptRoot 'acciones.ps1')

$hilos = [ordered]@{}
function Arrancar-Modulo($n) {
  if ($hilos.Contains($n) -or "$n" -cnotmatch '^[a-z]+$') { return }
  $f = Join-Path $PSScriptRoot "$n.ps1"; if (-not [IO.File]::Exists($f)) { $puente.Error($n, 'no existe'); $puente.Listo($n); return }
  $ps = [powershell]::Create().AddScript([IO.File]::ReadAllText($f)).AddArgument($estado).AddArgument($Datos)
  $hilos[$n] = @{ ps = $ps; asin = $ps.BeginInvoke(); visto = $false }
}
$nombre = ''
while (-not $puente.Fin) {
  $o = $puente.Siguiente(200)
  while ($o) {
    try {
      switch ($o.S('m')) {
        'modulo' { Arrancar-Modulo $o.S('n') }
        'pon' { $estado[$o.S('k')] = $o.V('v') }
        'cola' {
          $k = $o.S('k'); $v = $o.V('v')
          if ($k -in 'sucesosPedir', 'actPedir', 'optPedir') { $estado[$k] = $true }
          elseif ($k -cmatch 'Pedidos$' -and $null -ne $v) { $estado[$k].Enqueue($v) }
        }
        'acc' {
          $cod = 200; $cuerpo = '{"ok":true}'
          try {
            $txt = $o.S('c'); $b = $null; if ($txt) { $b = ConvertFrom-Json $txt }
            $r = $(switch -CaseSensitive ($o.S('f')) { 'Inicio-Lista' { Inicio-Lista } 'Inicio-Cambiar' { Inicio-Cambiar $b } 'Espacio-Carpeta' { Espacio-Carpeta $b } 'Espacio-Hacer' { Espacio-Hacer $b } 'Discos-Hacer' { Discos-Hacer $b } default { throw 'acción no válida' } })
            if ($r.mal) { $cod = 409; $cuerpo = Json ([ordered]@{ error = $r.mal }) } elseif ($r.json) { $cuerpo = $r.json }
          } catch { $cod = 400; $cuerpo = Json ([ordered]@{ error = "$($_.Exception.Message)" }) }
          $puente.Responder([int]$o.D('id'), $cod, $cuerpo)
        }
      }
    } catch { $puente.Error("$($o.S('m'))", "$_") }
    $o = $puente.Siguiente(0)
  }
  while ($estado.listos.TryDequeue([ref]$nombre)) { $puente.Publicar(); $puente.Listo($nombre); $hilos[$nombre].visto = $true }
  foreach ($n in @($hilos.Keys)) {
    $x = $hilos[$n]; if (-not $x.asin.IsCompleted) { continue }
    $e = $x.ps.InvocationStateInfo.Reason; if ($e -and $estado.seguir) { $puente.Error($n, "$($e.Message)") }   # un módulo caído se vuelve a arrancar la próxima vez que haga falta
    $puente.Publicar(); if (-not $x.visto) { $puente.Listo($n) }
    if ($e) { $x.ps.Dispose(); if ($n -in 'espacio', 'discos') { $estado.seguir = $false; break } ; $hilos.Remove($n) } else { $x.visto = $true }
  }
  if (-not $estado.seguir) { break }
}
# cierre: cada módulo termina lo que tiene entre manos. Espacio y Discos (que tocan archivos), sin prisa.
$estado.seguir = $false
foreach ($n in @($hilos.Keys)) {
  $max = $(if ($n -in 'espacio', 'discos') { 36000 } else { 150 })   # décimas de segundo
  for ($i = 0; $i -lt $max -and -not $hilos[$n].asin.IsCompleted; $i++) { [Threading.Thread]::Sleep(100) }
}
$puente.Publicar(); $turno.ReleaseMutex()
[Environment]::Exit(0)
