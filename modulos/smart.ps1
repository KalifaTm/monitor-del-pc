# Lectura SMART de los discos (necesita administrador: el servidor corre elevado).
# SATA: MSStorageDriver_FailurePredictData/Thresholds (atributos en bruto) + PredictFailure.
# Todos (también NVMe): Get-StorageReliabilityCounter (temperatura, errores, desgaste).

# Atributos que importan: id -> nombre en castellano y si un valor > 0 es mala señal
$SMART_NOMBRES = @{
  1 = 'Errores de lectura (tasa)'; 3 = 'Tiempo de arranque del motor'; 4 = 'Arranques/paradas del motor'
  5 = 'Sectores reasignados'; 7 = 'Errores de posicionamiento (tasa)'; 9 = 'Horas encendido'; 10 = 'Reintentos de arranque del motor'
  12 = 'Ciclos de encendido'; 167 = 'Bloques defectuosos (Kingston)'; 168 = 'Errores de fase SATA'; 169 = 'Bloques defectuosos'
  170 = 'Bloques de reserva'; 172 = 'Fallos de borrado'; 173 = 'Desgaste medio'; 177 = 'Desgaste nivelado'; 181 = 'Fallos de programación'
  182 = 'Fallos de borrado'; 184 = 'Errores de extremo a extremo'; 187 = 'Errores no corregibles notificados'; 188 = 'Órdenes caducadas'
  190 = 'Temperatura del aire'; 192 = 'Apagados bruscos'; 193 = 'Ciclos de carga del cabezal'; 194 = 'Temperatura'
  195 = 'Errores corregidos por ECC'; 196 = 'Reasignaciones'; 197 = 'Sectores pendientes'; 198 = 'Sectores incorregibles'
  199 = 'Errores de cable (CRC)'; 200 = 'Errores de escritura (tasa)'; 218 = 'Errores de interfaz'; 220 = 'Desplazamiento del disco'
  222 = 'Horas cargando'; 223 = 'Reintentos de carga'; 224 = 'Fricción de carga'; 226 = 'Tiempo de carga'; 231 = 'Vida restante'
  232 = 'Reserva disponible'; 233 = 'Desgaste (NAND)'; 241 = 'Escrito en total'; 242 = 'Leído en total'; 244 = 'Ciclos de borrado medios'
}
# los que de verdad avisan de un disco que se muere (si suben, hay que preocuparse)
$SMART_GRAVES = @{ 5 = 'reasignados'; 197 = 'pendientes'; 198 = 'incorregibles'; 187 = 'reportados'; 199 = 'crc'; 167 = 'defectuosos'; 169 = 'defectuosos' }

function Leer-Smart {
  $discos = @{}
  $wmiDisco = @{}
  foreach ($w in @(Get-CimInstance Win32_DiskDrive -ErrorAction SilentlyContinue)) {
    $wmiDisco["$($w.PNPDeviceID)".ToUpper()] = $w
    $discos["$($w.Index)"] = [ordered]@{ num = [int]$w.Index; modelo = "$($w.Model)".Trim(); serie = "$($w.SerialNumber)".Trim(); bus = "$($w.InterfaceType)"; predice = $null; temp = $null; atributos = @() }
  }
  $Num = { param($inst) $k = ("$inst" -replace '_\d+$', '').ToUpper(); if ($wmiDisco.ContainsKey($k)) { "$($wmiDisco[$k].Index)" } }

  # umbrales del fabricante por disco
  $umbrales = @{}
  foreach ($t in @(Get-CimInstance -Namespace root\wmi -ClassName MSStorageDriver_FailurePredictThresholds -ErrorAction SilentlyContinue)) {
    $n = & $Num $t.InstanceName; if ($null -eq $n) { continue }
    $b = $t.VendorSpecific; $u = @{}
    for ($i = 2; $i + 12 -le $b.Count; $i += 12) { if ($b[$i]) { $u[[int]$b[$i]] = [int]$b[$i + 1] } }
    $umbrales[$n] = $u
  }
  foreach ($p in @(Get-CimInstance -Namespace root\wmi -ClassName MSStorageDriver_FailurePredictStatus -ErrorAction SilentlyContinue)) {
    $n = & $Num $p.InstanceName; if ($null -ne $n -and $discos.ContainsKey($n)) { $discos[$n].predice = [bool]$p.PredictFailure }
  }
  foreach ($f in @(Get-CimInstance -Namespace root\wmi -ClassName MSStorageDriver_FailurePredictData -ErrorAction SilentlyContinue)) {
    $n = & $Num $f.InstanceName; if ($null -eq $n -or -not $discos.ContainsKey($n)) { continue }
    $b = $f.VendorSpecific; $lista = New-Object System.Collections.Generic.List[object]
    for ($i = 2; $i + 12 -le $b.Count; $i += 12) {
      $id = [int]$b[$i]; if (-not $id) { continue }
      # sin umbral del fabricante = no es un atributo real (relleno al final de la tabla)
      if ($umbrales[$n] -and $umbrales[$n].Count -and -not $umbrales[$n].ContainsKey($id)) { continue }
      $raw = [uint64]0; for ($k = 5; $k -ge 0; $k--) { $raw = $raw * 256 + $b[$i + 5 + $k] }
      $valor = [int]$b[$i + 3]; $peor = [int]$b[$i + 4]
      $umbral = $(if ($umbrales[$n]) { $umbrales[$n][$id] } else { $null })
      # temperatura: solo el byte bajo es la actual (los otros guardan mín/máx)
      $bruto = $(if ($id -in 190, 194) { [double]($raw -band 0xFF) } else { [double]$raw })
      $lista.Add([ordered]@{ id = $id; nombre = $(if ($SMART_NOMBRES[$id]) { $SMART_NOMBRES[$id] } else { "Atributo $id" }); valor = $valor; peor = $peor; umbral = $umbral; bruto = $bruto
          grave = $SMART_GRAVES.ContainsKey($id); fallando = [bool]($umbral -and $valor -and $valor -le $umbral) })
      if ($SMART_GRAVES.ContainsKey($id)) { $c = $SMART_GRAVES[$id]; $discos[$n][$c] = [double]$discos[$n][$c] + $bruto }
      if ($id -eq 194 -and $null -eq $discos[$n].temp) { $discos[$n].temp = $bruto }
    }
    $discos[$n].atributos = $lista.ToArray()
  }
  # NVMe y temperatura de todos: contadores de fiabilidad de Windows
  try {
    foreach ($pd in @(Get-PhysicalDisk -ErrorAction Stop)) {
      $n = "$($pd.DeviceId)"; if (-not $discos.ContainsKey($n)) { continue }
      $discos[$n].medio = "$($pd.MediaType)"; $discos[$n].estadoWin = "$($pd.HealthStatus)"
      $r = $pd | Get-StorageReliabilityCounter -ErrorAction SilentlyContinue
      if ($r) {
        if ($r.Temperature) { $discos[$n].temp = [double]$r.Temperature }
        if ($r.TemperatureMax) { $discos[$n].tempMax = [double]$r.TemperatureMax }
        if ($null -ne $r.ReadErrorsUncorrected) { $discos[$n].erroresLectura = [double]$r.ReadErrorsUncorrected }
        if ($null -ne $r.WriteErrorsUncorrected) { $discos[$n].erroresEscritura = [double]$r.WriteErrorsUncorrected }
        if ($null -ne $r.Wear) { $discos[$n].desgasteWin = [double]$r.Wear }
      }
    }
  } catch {}
  @($discos.Values | Sort-Object { $_.num })
}

# Nivel de un disco: 'mal' si el propio disco predice fallo o tiene sectores pendientes/incorregibles,
# 'aviso' si tiene sectores reasignados o errores de cable, 'ok' si no.
function Nivel-Smart($s) {
  if ($s.predice -or @($s.atributos | Where-Object { $_.fallando }).Count -or [double]$s.pendientes -gt 0 -or [double]$s.incorregibles -gt 0) { return 'mal' }
  # los errores de cable (crc) no cuentan: son del cable o el conector, no del disco (sí avisan si suben)
  if ([double]$s.reasignados -gt 0 -or [double]$s.reportados -gt 0 -or [double]$s.defectuosos -gt 0) { return 'aviso' }
  'ok'
}
