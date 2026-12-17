# Hilo de «Qué ocupa sitio» y «Duplicados»: analiza (solo lee) y manda a la Papelera lo que la página pide.
# La página solo manda números del último análisis; las comprobaciones de seguridad están en Discos.cs.
# Con una partida abierta el análisis se pausa solo.
param($estado, $raiz)
$ErrorActionPreference = 'SilentlyContinue'
function Ms($fecha) { [int64](($fecha.ToUniversalTime() - [datetime]'1970-01-01').TotalMilliseconds) }
function Json($o) { ConvertTo-Json -InputObject $o -Depth 6 -Compress }

$archReg = Join-Path $raiz 'papelera-registro.json'
$archDia = Join-Path $raiz 'papelera-registro.diario'   # lo movido desde el último guardado, una línea por archivo: por si el monitor muere de golpe
$registro = New-Object System.Collections.ArrayList
if (Test-Path -LiteralPath $archReg) {
  try { foreach ($x in (ConvertFrom-Json ([IO.File]::ReadAllText($archReg)))) { [void]$registro.Add([ordered]@{ n = [int]$x.n; t = [int64]$x.t; ruta = "$($x.ruta)"; bytes = [int64]$x.bytes; estado = "$($x.estado)"; sitio = $x.sitio; carpetas = $x.carpetas }) } }
  catch { Copy-Item -LiteralPath $archReg "$archReg.roto" -Force }   # no se pierde aunque esté dañado
}
$deDiario = 0
if (Test-Path -LiteralPath $archDia) {
  $ya = @{}; foreach ($x in $registro) { $ya["$($x.n)"] = $true }
  $iba = @{}
  foreach ($lin in [IO.File]::ReadAllLines($archDia)) {
    $x = $null; try { $x = ConvertFrom-Json $lin } catch {}   # la última línea puede estar a medias
    foreach ($v in $x.voy) { if ($v.ruta) { $iba["$($v.ruta)"] = [int64]$v.bytes } }
    if ($x -and $x.ruta -and -not $ya["$($x.n)"]) { [void]$registro.Add([ordered]@{ n = [int]$x.n; t = [int64]$x.t; ruta = "$($x.ruta)"; bytes = [int64]$x.bytes; estado = "$($x.estado)"; sitio = $x.sitio; carpetas = $x.carpetas }); $deDiario++ }
  }
}
$sig = 1; foreach ($x in $registro) { if ($x.n -ge $sig) { $sig = $x.n + 1 } }
# si murió justo al mover uno: ya no está en su sitio ni quedó apuntado, pero Windows sabe dónde lo puso
if ($iba) {
  foreach ($r in @($iba.Keys)) {
    if ([IO.File]::Exists($r) -or @($registro | Where-Object { $_.ruta -eq $r -and $_.estado -eq 'papelera' }).Count) { continue }
    $sitio = $null; try { $sitio = [Papelera]::Buscar($r, $iba[$r]) } catch {}
    if ($sitio) { [void]$registro.Add([ordered]@{ n = $sig++; t = Ms (Get-Date); ruta = $r; bytes = $iba[$r]; estado = 'papelera'; sitio = $sitio; carpetas = $null }); $deDiario++ }
  }
}
function Guardar-Registro {
  # primero se olvidan los más antiguos ya restaurados; lo que sigue en la Papelera, solo si hay demasiado
  if ($registro.Count -gt 2000) { foreach ($x in @($registro | Where-Object { $_.estado -ne 'papelera' } | Select-Object -First ($registro.Count - 2000))) { $registro.Remove($x) } }
  while ($registro.Count -gt 8000) { $registro.RemoveAt(0) }
  try { [IO.File]::WriteAllText("$archReg.tmp", (Json @($registro))); Move-Item -LiteralPath "$archReg.tmp" $archReg -Force -ErrorAction Stop; [IO.File]::Delete($archDia) }
  catch { $script:errorTxt = "No se ha podido guardar la lista de restaurar ($($_.Exception.Message)). Lo movido está en la Papelera de Windows: si cierras el monitor, restáuralo desde allí." }
  Publicar-Registro
}
function Publicar-Registro {
  $l = New-Object System.Collections.ArrayList
  for ($i = $registro.Count - 1; $i -ge 0 -and $l.Count -lt 300; $i--) { $x = $registro[$i]; [void]$l.Add([ordered]@{ n = $x.n; t = $x.t; ruta = $x.ruta; bytes = $x.bytes; estado = $x.estado }) }
  $estado.espRegistro = Json ([ordered]@{ lista = @($l) })
}
# Análisis guardados: uno por unidad en analisis\. Se quedan hasta que el usuario vuelve a analizar esa unidad.
$dirAna = Join-Path $raiz 'analisis'; $guardados = [ordered]@{}; $sinGuardar = $false; $guardadoDe = ''
function Archivo-De($r) { Join-Path $dirAna (($r -replace '[^A-Za-z0-9]+', '_').Trim('_') + '.analisis') }
function Leer-Guardados {
  $guardados.Clear()
  foreach ($f in @(Get-ChildItem -LiteralPath $dirAna -Filter '*.analisis' -File)) {
    try { $c = [Explorador]::Cabecera($f.FullName); if ($f.FullName -eq (Archivo-De $c[0])) { $guardados["$($c[0])"] = [ordered]@{ raiz = $c[0]; fin = $c[3]; archivos = $c[4]; bytes = $c[5] } } } catch {}
  }
}
function Guardar-Analisis {
  $e = $script:exp; $script:sinGuardar = $false
  if (-not $e -or -not $e.Terminado -or $e.Cortado -or $e.Error -or $e.DupOcupado) { return }
  try { $null = [IO.Directory]::CreateDirectory($dirAna); $e.Guardar((Archivo-De $e.Raiz)); Leer-Guardados }
  catch { $m = $_.Exception; if ($m.InnerException) { $m = $m.InnerException }; $script:errorTxt = "No se ha podido guardar el análisis ($($m.Message)): al cerrar el monitor habrá que repetirlo." }
}
function Ver-Guardado($r) {
  $r = [Explorador]::Norm($r); if (-not $guardados.Contains($r) -or ($script:exp -and $script:exp.Raiz -eq $r -and -not $script:exp.Cortado)) { return }
  if ($script:sinGuardar) { Guardar-Analisis }
  $script:ocupado = "Abriendo el análisis guardado de $r…"; Publicar
  try { $n = [Explorador]::Cargar((Archivo-De $r)) }
  catch {
    $m = $_.Exception; if ($m.InnerException) { $m = $m.InnerException }
    $guardados.Remove($r); $script:errorTxt = "El análisis guardado de $r no sirve ($($m.Message)). Vuelve a analizar esa unidad."; return
  }
  $mov = @($registro | Where-Object { $_.t -ge $n.Fin }); if ($mov.Count) { $n.Ajustar([string[]]@($mov | ForEach-Object { $_.ruta }), [bool[]]@($mov | ForEach-Object { $_.estado -eq 'papelera' })) }
  Vaciar-Listas; $script:listasDe = ''; $script:dupDe = ''; $script:guardadoDe = "$($n.Id) $($n.DupEstado)"; $script:exp = $n; $estado.espObj = $n
}

$exp = $null; $ultimo = $null; $ocupado = $null; $errorTxt = $null; $listasDe = ''; $dupDe = ''

function Publicar {
  $e = $script:exp
  $o = [ordered]@{ estado = 'nada'; error = $script:errorTxt; ocupado = $script:ocupado; ultimo = $script:ultimo; guardados = @($guardados.Values) }
  if ($e) {
    $o.estado = $(if (-not $e.Terminado) { if ($e.Pausa) { 'pausado' } else { 'analizando' } } elseif ($e.Cortado) { 'cancelado' } else { 'listo' })
    $o.id = $e.Id; $o.raiz = $e.Raiz; $o.archivos = $e.Archivos; $o.bytes = $e.Bytes; $o.actual = $e.Actual; $o.inaccesibles = $e.Inaccesibles; $o.fin = $e.Fin
    if ($e.Error) { $o.error = $e.Error }
    $de = $e.DupEstado; if ($de -eq 'buscando' -and $e.Pausa) { $de = 'pausado' }
    $o.dup = [ordered]@{ estado = $de; hechos = $e.DupHechos; total = $e.DupTotal; grupos = $(if ($e.DupOcupado) { 0 } else { $e.Grupos.Count }); sobra = $e.DupSobra }
    $o.vacias = $(if ($e.Terminado) { @($e.Vacias | Where-Object { -not $_.Fuera }).Count } else { 0 })
  }
  $estado.espJson = Json $o
}
function Publicar-Listas {
  $e = $script:exp; if (-not $e -or -not $e.Terminado) { return }
  $estado.espGrandes = Json ([ordered]@{ id = $e.Id; lista = @($e.Grandes | ForEach-Object { [ordered]@{ i = $_.I; ruta = $_.Ruta; bytes = $_.Bytes; mod = $_.ModMs; prot = $_.Prot; fuera = $_.Fuera } }) })
  $estado.espVacias = Json ([ordered]@{ id = $e.Id; lista = @($e.Vacias | Select-Object -First 1000 | ForEach-Object { [ordered]@{ i = $_.I; ruta = $_.Ruta; fuera = $_.Fuera } }) })
}
function Publicar-Duplicados {
  $e = $script:exp; if (-not $e -or $e.DupOcupado) { return }
  $g = @(for ($k = 0; $k -lt $e.Grupos.Count -and $k -lt 500; $k++) { [ordered]@{ bytes = $e.Grupos[$k][0].Bytes; archivos = @($e.Grupos[$k] | ForEach-Object { [ordered]@{ i = $_.I; ruta = $_.Ruta; mod = $_.ModMs; fuera = $_.Fuera } }) } })
  $estado.espDup = Json ([ordered]@{ id = $e.Id; grupos = $g; recortado = ($e.Grupos.Count -gt 500) })
}
function Vaciar-Listas { $estado.espGrandes = '{}'; $estado.espDup = '{}'; $estado.espVacias = '{}' }

function Borrar($p) {
  $e = $script:exp
  if (-not $e -or -not $e.Terminado -or $e.DupOcupado -or "$($p.id)" -ne $e.Id) { $script:ultimo = [ordered]@{ t = Ms (Get-Date); titulo = 'No se ha movido nada: el análisis ha cambiado. Vuelve a elegir.'; ok = 0; mal = 0; bytes = 0; detalle = @() }; return }
  $ids = [int[]]@($p.ids); $vacias = $p.tipo -eq 'borrarVacias'
  $script:ocupado = $(if ($vacias) { "Quitando $($ids.Count) carpetas vacías…" } else { "Comprobando y moviendo $($ids.Count) archivos a la Papelera…" }); Publicar
  # De uno en uno (los duplicados, por grupos enteros: así se sabe qué copia se queda), apuntando lo movido cada 2 segundos.
  # Si el monitor se cierra a la mitad, para entre archivo y archivo y lo ya movido se puede restaurar igual.
  $trozos = New-Object System.Collections.ArrayList
  if ($p.tipo -eq 'borrarDuplicados') {
    $faltan = New-Object 'System.Collections.Generic.HashSet[int]' (, $ids)
    foreach ($g in $e.Grupos) { $t = @(foreach ($a in $g) { if ($faltan.Remove($a.I)) { $a.I } }); if ($t.Count) { [void]$trozos.Add([int[]]$t) } }
    if ($faltan.Count) { [void]$trozos.Add([int[]]@($faltan)) }
  } else { foreach ($i in ($ids | Select-Object -Unique)) { [void]$trozos.Add([int[]]@($i)) } }
  $porId = @{}; if (-not $vacias) { foreach ($a in $e.Grandes) { $porId[$a.I] = $a }; foreach ($g in $e.Grupos) { foreach ($a in $g) { $porId[$a.I] = $a } } }
  $r = New-Object Resultado; $hechos = 0; $cambios = $false; $ultG = Get-Date
  foreach ($t in $trozos) {
    if (-not $estado.seguir) { break }
    $voy = @(foreach ($i in $t) { if ($porId[$i]) { [ordered]@{ ruta = $porId[$i].Ruta; bytes = $porId[$i].Bytes } } })
    if ($voy.Count) { try { [IO.File]::AppendAllText($archDia, (Json ([ordered]@{ voy = $voy })) + "`n") } catch {} }
    $x = $(switch ($p.tipo) { 'borrarGrandes' { $e.BorrarGrandes($t) } 'borrarDuplicados' { $e.BorrarDuplicados($t) } 'borrarVacias' { $e.BorrarVacias($t) } })
    $r.Ok += $x.Ok; $r.Mal += $x.Mal; $r.Bytes += $x.Bytes; $r.Detalle.AddRange($x.Detalle); $hechos += $t.Count; $ahora = Ms (Get-Date); $script:sinGuardar = $true
    $desde = $registro.Count
    foreach ($m in $x.Movidos) { [void]$registro.Add([ordered]@{ n = $script:sig++; t = $ahora; ruta = $m[0]; bytes = $m[2]; estado = 'papelera'; sitio = $m[1]; carpetas = $null }); $cambios = $true }
    foreach ($c in $x.Carpetas) { [void]$registro.Add([ordered]@{ n = $script:sig++; t = $ahora; ruta = $c[$c.Count - 1]; bytes = 0; estado = 'papelera'; sitio = $null; carpetas = @($c) }); $cambios = $true }
    if ($registro.Count -gt $desde) { try { [IO.File]::AppendAllText($archDia, (@(for ($q = $desde; $q -lt $registro.Count; $q++) { Json $registro[$q] }) -join "`n") + "`n") } catch {} }
    if (((Get-Date) - $ultG).TotalSeconds -ge 2) {
      if ($cambios) { Guardar-Registro; $cambios = $false }
      $script:ocupado = $(if ($vacias) { "Quitando carpetas vacías: $hechos de $($ids.Count)…" } else { "Comprobando y moviendo a la Papelera: $hechos de $($ids.Count)…" }); Publicar; $ultG = Get-Date
    }
  }
  if ($cambios -or (Test-Path -LiteralPath $archDia)) { Guardar-Registro }
  $ahora = Ms (Get-Date)
  $script:ultimo = [ordered]@{ t = $ahora; titulo = $(if ($vacias) { 'Carpetas vacías quitadas' } else { 'Movido a la Papelera' }); ok = $r.Ok; mal = $r.Mal; bytes = $r.Bytes; detalle = @($r.Detalle | Select-Object -First 100 | ForEach-Object { , @($_[0], $_[1]) }) }
  Publicar-Listas; Publicar-Duplicados
}
function Restaurar($n) {
  $x = $registro | Where-Object { $_.n -eq $n } | Select-Object -First 1; if (-not $x -or $x.estado -ne 'papelera') { return }
  $m = $null
  try {
    if ($x.carpetas) { foreach ($c in $x.carpetas) { $null = [IO.Directory]::CreateDirectory($c) } }
    else { $m = [Papelera]::Restaurar($x.sitio, $x.ruta, $x.bytes) }
  } catch { $m = "$($_.Exception.InnerException.Message)"; if (-not $m) { $m = "$($_.Exception.Message)" } }
  if (-not $m) { $x.estado = 'restaurado'; Guardar-Registro; if ($script:exp -and $script:exp.Terminado -and -not $script:exp.DupOcupado) { $script:exp.Devuelto($x.ruta); $script:sinGuardar = $true; Publicar-Listas; Publicar-Duplicados } }
  $det = @(); if ($m) { $det = @(, @($x.ruta, $m)) }
  $script:ultimo = [ordered]@{ t = Ms (Get-Date); titulo = $(if ($m) { 'No se ha podido restaurar' } else { 'Restaurado en su sitio' }); ok = $(if ($m) { 0 } else { 1 }); mal = $(if ($m) { 1 } else { 0 }); bytes = $x.bytes; detalle = $det }
}

Leer-Guardados
Vaciar-Listas; if ($deDiario) { Guardar-Registro } else { Publicar-Registro }; Publicar
while ($estado.seguir) {
  $p = $null
  if ($estado.espPedidos.TryDequeue([ref]$p)) {
    $errorTxt = $null
    try {
      switch ($p.tipo) {
        'analizar' {
          if (-not $exp -or ($exp.Terminado -and -not $exp.DupOcupado)) {
            if ($sinGuardar) { Guardar-Analisis }
            Vaciar-Listas; $exp = New-Object Explorador $p.ruta; $estado.espObj = $exp; $exp.Pausa = [bool]$estado.juegoNombre; $exp.Lanzar()
          }
        }
        'duplicados' { if ($exp) { if ($exp.LanzarDuplicados()) { $estado.espDup = '{}'; $dupDe = '' } } }
        'ver' { if (-not $exp -or ($exp.Terminado -and -not $exp.DupOcupado)) { Ver-Guardado "$($p.ruta)" } }
        'restaurar' { Restaurar ([int]$p.n) }
        default { Borrar $p }
      }
    } catch { $errorTxt = "$($_.Exception.Message)" }
    $ocupado = $null; Publicar
  } elseif ($sinGuardar -and $exp.Terminado -and -not $exp.DupOcupado) { Guardar-Analisis; Publicar }   # sin nada pendiente: se guarda lo movido o devuelto
  else { Start-Sleep -Milliseconds 300 }
  if ($exp) {
    $activo = -not $exp.Terminado -or $exp.DupOcupado
    $exp.Pausa = [bool]$estado.juegoNombre
    if ($exp.Terminado -and $listasDe -ne $exp.Id) { $listasDe = $exp.Id; Publicar-Listas; Publicar }
    $cl = "$($exp.Id) $($exp.DupEstado)"
    if (-not $exp.DupOcupado -and $exp.DupEstado -ne 'nada' -and $dupDe -ne $cl) { $dupDe = $cl; Publicar-Duplicados; Publicar }
    if ($activo) { Publicar }
    elseif ($exp.Cortado) { if (-not $exp.Error -and $guardados.Contains($exp.Raiz)) { Ver-Guardado $exp.Raiz; $ocupado = $null; Publicar } }   # cancelado: sigue valiendo el anterior
    elseif (-not $exp.DupOcupado) {
      $cl = "$($exp.Id) $($exp.DupEstado)"
      if ($guardadoDe -ne $cl) { $guardadoDe = $cl; if ($exp.DupEstado -in 'nada', 'listo') { Guardar-Analisis; Publicar } }
    }
  }
}
if ($exp) { if ($sinGuardar) { Guardar-Analisis }; $exp.Cancelar = $true }
