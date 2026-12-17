# Acciones con respuesta inmediata que pide la página: programas de inicio de Windows, carpetas analizadas y pedidos de
# Espacio y Discos. Cada una devuelve @{ json } o @{ mal = motivo }.
function Json($o) { ConvertTo-Json -InputObject $o -Depth 5 -Compress }

# ---------- Programas de inicio (los mismos que el Administrador de tareas) ----------
# Activado/desactivado se guarda en Explorer\StartupApproved: primer byte par = activado, impar = desactivado.
$RAIZ_INICIO = 'Software\Microsoft\Windows\CurrentVersion'
function Fuentes-Inicio {
  @(
    @{ tipo = 'reg'; ambito = 'usuario'; ruta = "HKCU:\$RAIZ_INICIO\Run"; aprob = "HKCU:\$RAIZ_INICIO\Explorer\StartupApproved\Run" }
    @{ tipo = 'reg'; ambito = 'todos'; ruta = "HKLM:\$RAIZ_INICIO\Run"; aprob = "HKLM:\$RAIZ_INICIO\Explorer\StartupApproved\Run" }
    @{ tipo = 'reg'; ambito = 'todos'; ruta = "HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run"; aprob = "HKLM:\$RAIZ_INICIO\Explorer\StartupApproved\Run32" }
    @{ tipo = 'carpeta'; ambito = 'usuario'; ruta = [Environment]::GetFolderPath('Startup'); aprob = "HKCU:\$RAIZ_INICIO\Explorer\StartupApproved\StartupFolder" }
    @{ tipo = 'carpeta'; ambito = 'todos'; ruta = [Environment]::GetFolderPath('CommonStartup'); aprob = "HKLM:\$RAIZ_INICIO\Explorer\StartupApproved\StartupFolder" }
  )
}
function Exe-De($comando) {
  $c = [Environment]::ExpandEnvironmentVariables("$comando".Trim())
  if ($c -match '^"([^"]+)"') { return $Matches[1] }
  if ($c -match '^(.+?\.exe)\b') { return $Matches[1] }
  ($c -split ' ')[0]
}
function Programas-Inicio {
  # memoria en uso ahora mismo de cada ejecutable que está en marcha
  $enMarcha = @{}
  foreach ($p in Get-Process) { try { if ($p.Path) { $k = $p.Path.ToLower(); $enMarcha[$k] = [double]$enMarcha[$k] + $p.PrivateMemorySize64 } } catch {} }
  $shell = New-Object -ComObject WScript.Shell
  $lista = @()
  foreach ($f in Fuentes-Inicio) {
    $entradas = @()
    if ($f.tipo -eq 'reg') {
      $k = Get-Item -LiteralPath $f.ruta -ErrorAction SilentlyContinue
      if ($k) { foreach ($n in $k.GetValueNames()) { if ($n) { $entradas += @{ nombre = $n; clave = $n; comando = "$($k.GetValue($n))" } } } }
    } elseif ($f.ruta -and (Test-Path -LiteralPath $f.ruta)) {
      foreach ($a in Get-ChildItem -LiteralPath $f.ruta -File | Where-Object { $_.Name -ne 'desktop.ini' }) {
        $cmd = $a.FullName
        if ($a.Extension -eq '.lnk') { try { $l = $shell.CreateShortcut($a.FullName); $cmd = "`"$($l.TargetPath)`" $($l.Arguments)".Trim() } catch {} }
        $entradas += @{ nombre = $a.BaseName; clave = $a.Name; comando = $cmd }
      }
    }
    $aprob = Get-Item -LiteralPath $f.aprob -ErrorAction SilentlyContinue
    foreach ($e in $entradas) {
      $bytes = $(if ($aprob) { $aprob.GetValue($e.clave) })
      $activo = -not ($bytes -and $bytes.Length -gt 0 -and ($bytes[0] -band 1))
      $exe = Exe-De $e.comando
      $vi = $null; try { if ($exe -and (Test-Path -LiteralPath $exe)) { $vi = (Get-Item -LiteralPath $exe).VersionInfo } } catch {}
      $ram = $(if ($exe) { $enMarcha["$exe".ToLower()] })
      $lista += [ordered]@{
        id = "$($f.tipo)|$($f.aprob)|$($e.clave)"; nombre = $e.nombre; activo = $activo; ambito = $f.ambito; donde = $(if ($f.tipo -eq 'reg') { 'registro' } else { 'carpeta Inicio' })
        editor = $(if ($vi -and $vi.CompanyName) { "$($vi.CompanyName)".Trim() } else { '' }); descripcion = $(if ($vi -and $vi.FileDescription) { "$($vi.FileDescription)".Trim() } else { '' })
        comando = $e.comando; existe = [bool]($exe -and (Test-Path -LiteralPath $exe)); enMarcha = $null -ne $ram; ramMB = $(if ($ram) { [math]::Round($ram / 1MB) } else { $null })
      }
    }
  }
  $lista | Sort-Object { -not $_.activo }, { $_.nombre }
}
function Cambiar-Inicio($id, [bool]$activar) {
  $e = (Programas-Inicio) | Where-Object { $_.id -eq $id } | Select-Object -First 1
  if (-not $e) { throw 'ese programa de inicio ya no existe' }
  $tipo, $aprob, $clave = $id -split '\|', 3
  if (-not (Test-Path -LiteralPath $aprob)) { $null = New-Item -Path $aprob -Force }   # solo si no existe: New-Item -Force borraría una clave que ya existe
  $bytes = $(if ($activar) { [byte[]](2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0) } else { [byte[]](@(3, 0, 0, 0) + [BitConverter]::GetBytes([DateTime]::Now.ToFileTimeUtc())) })
  Set-ItemProperty -LiteralPath $aprob -Name $clave -Value $bytes -Type Binary
  [ordered]@{ ok = $true; nombre = $e.nombre; activo = $activar }
}

function Inicio-Lista { @{ json = Json @(Programas-Inicio) } }
function Inicio-Cambiar($b) { @{ json = Json (Cambiar-Inicio "$($b.id)" ([bool]$b.activar)) } }

# ---------- Espacio: carpetas del último análisis y pedidos ----------
function Espacio-Carpeta($b) {
  $e = $estado.espObj; if (-not $e -or -not $e.Terminado) { return @{ json = '{}' } }
  $r = "$($b.ruta)"; if (-not $r) { $r = $e.Raiz }
  $r = [Explorador]::Norm($r); $h = $e.HijosDe($r, 200)
  @{ json = Json ([ordered]@{ ruta = $r; total = $e.Tamanos[$r]; sueltos = $e.Sueltos[$r]
      padre = $(if ($r.Length -gt 3 -and $r -ne $e.Raiz) { [Explorador]::Norm((Split-Path $r)) } else { $null })
      hijos = $(if ($null -ne $h) { , @($h | ForEach-Object { , @($_[0], $_[1]) }) } else { $null }) }) }
}
function Espacio-Hacer($b) {
  $que = "$($b.tipo)"; $e = $estado.espObj; $mal = $null
  $activo = $e -and (-not $e.Terminado -or $e.DupOcupado)
  if ($que -eq 'cancelar') { if ($activo) { $e.Cancelar = $true } }
  elseif ($activo) { $mal = 'Hay un análisis en marcha: espera o cancélalo' }
  elseif ($que -eq 'analizar') {
    $r = "$($b.ruta)"
    if ($r -notmatch '^[A-Za-z]:\\' -or -not [IO.Directory]::Exists($r) -or (New-Object IO.DriveInfo $r.Substring(0, 1)).DriveType -ne 'Fixed') { $mal = 'Esa unidad no se puede analizar' }
    else { $estado.espPedidos.Enqueue(@{ tipo = 'analizar'; ruta = $r }) }
  }
  elseif ($que -eq 'ver') { if ("$($b.ruta)" -match '^[A-Za-z]:\\') { $estado.espPedidos.Enqueue(@{ tipo = 'ver'; ruta = "$($b.ruta)" }) } else { $mal = 'Esa unidad no es válida' } }
  elseif ($que -eq 'duplicados') { if (-not $e -or $e.Cortado) { $mal = 'Antes hay que analizar la unidad entera' } else { $estado.espPedidos.Enqueue(@{ tipo = 'duplicados' }) } }
  elseif ($que -in 'borrarGrandes', 'borrarDuplicados', 'borrarVacias') {
    $ids = @($b.ids | Where-Object { "$_" -match '^\d{1,9}$' } | ForEach-Object { [int]$_ })
    if (-not $e -or "$($b.id)" -ne $e.Id) { $mal = 'El análisis ha cambiado: vuelve a elegir' }
    elseif (-not $ids.Count -or $ids.Count -gt 5000) { $mal = 'No hay nada elegido (o hay demasiado)' }
    else { $estado.espPedidos.Enqueue(@{ tipo = $que; id = $e.Id; ids = $ids }) }
  }
  elseif ($que -eq 'restaurar' -and "$($b.n)" -match '^\d{1,9}$') { $estado.espPedidos.Enqueue(@{ tipo = 'restaurar'; n = [int]$b.n }) }
  else { $mal = 'Acción no válida' }
  @{ mal = $mal }
}

# ---------- Discos ----------
function Discos-Hacer($b) {
  $que = "$($b.tipo)"; $let = "$($b.letra)".ToUpper(); $mal = $null
  if ($que -eq 'cancelar') { $estado.discosCancelar = $true }
  elseif ($que -eq 'leer') { $estado.discosPedidos.Enqueue(@{ tipo = 'leer' }) }
  elseif ($que -eq 'test' -and "$($b.num)" -match '^\d{1,2}$') { $estado.discosPedidos.Enqueue(@{ tipo = 'test'; num = [int]$b.num }) }
  elseif ($que -in 'velocidad', 'optimizar' -and $let -cmatch '^[A-Z]:$') {
    if ($estado.discosPedidos.Count -or "$($estado.discosJson)" -match '"ocupado":\{') { $mal = 'Ya hay una prueba u optimización en marcha' }
    else { $estado.discosPedidos.Enqueue(@{ tipo = $que; letra = $let }) }
  }
  else { $mal = 'Acción no válida' }
  @{ mal = $mal }
}
