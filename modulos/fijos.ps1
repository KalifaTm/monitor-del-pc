# Datos fijos del equipo (placa, procesador, memoria, discos...): una vez por arranque.
param($estado)
$ErrorActionPreference = 'SilentlyContinue'
$inv = [Globalization.CultureInfo]::InvariantCulture
function Num($v) { if ("$v" -match '^\s*([\d.]+)') { [double]::Parse($Matches[1], $inv) } else { $null } }
function Redondea($v, $dec = 1) { if ($null -eq $v -or [double]::IsNaN($v)) { $null } else { [math]::Round($v, $dec) } }
$smi = (Get-Command nvidia-smi -ErrorAction SilentlyContinue).Source
$p = Get-CimInstance Win32_Processor | Select-Object -First 1
$so = Get-CimInstance Win32_OperatingSystem
$placa = Get-CimInstance Win32_BaseBoard
$bios = Get-CimInstance Win32_BIOS
$nucleos = [Environment]::ProcessorCount
$info = [ordered]@{
  equipo = $env:COMPUTERNAME
  so     = "$($so.Caption) ($($so.Version))"
  placa  = "$($placa.Manufacturer) $($placa.Product)".Trim()
  bios   = "$($bios.Manufacturer) $($bios.SMBIOSBIOSVersion)".Trim()
  cpu    = [ordered]@{ nombre = $p.Name.Trim(); nucleos = $p.NumberOfCores; hilos = $nucleos; mhzBase = $p.MaxClockSpeed; l2KB = $p.L2CacheSize; l3KB = $p.L3CacheSize }
  ram    = [ordered]@{
    totalGB = Redondea ($so.TotalVisibleMemorySize / 1MB)
    modulos = @(Get-CimInstance Win32_PhysicalMemory | ForEach-Object { [ordered]@{ capGB = [int]($_.Capacity / 1GB); mhz = $_.ConfiguredClockSpeed; parte = "$($_.PartNumber)".Trim(); ranura = "$($_.BankLabel) $($_.DeviceLocator)".Trim() } })
    ranuras = (Get-CimInstance Win32_PhysicalMemoryArray | Measure-Object MemoryDevices -Sum).Sum
  }
  discos = @(Get-PhysicalDisk | Sort-Object { [int]$_.DeviceId } | ForEach-Object { [ordered]@{ num = [int]$_.DeviceId; modelo = $_.FriendlyName; tipo = "$($_.MediaType)"; bus = "$($_.BusType)"; tamGB = [int]($_.Size / 1GB) } })
  red    = @(Get-CimInstance Win32_NetworkAdapter -Filter 'NetEnabled=true' | ForEach-Object { [ordered]@{ nombre = $_.Name; mbps = [int]($_.Speed / 1e6) } })
  portatil = ((Get-CimInstance Win32_ComputerSystem).PCSystemType -eq 2)
}
# gráficas: las ordena Equipo.cs (la primera es la principal)
$brutas = @(Get-CimInstance Win32_VideoController | ForEach-Object { [ordered]@{ nombre = "$($_.Name)"; pnp = "$($_.PNPDeviceID)"; driver = "$($_.DriverVersion)"; inf = "$($_.InfFilename)"; error = $_.ConfigManagerErrorCode; ramMB = $(if ($_.AdapterRAM -gt 0) { [int]($_.AdapterRAM / 1MB) }) } })
$g = ConvertFrom-Json ([Equipo]::GraficasJson((ConvertTo-Json @{ l = $brutas } -Depth 4 -Compress)))
$info.graficas = @($g.l); if ($g.l.Count) { $info.gpu = $g.l[0] }
if ($smi) {
  $c = (& $smi --query-gpu=name,driver_version,memory.total,clocks.max.gr,clocks.max.mem,pcie.link.gen.max,pcie.link.width.max,power.default_limit,vbios_version --format=csv,noheader,nounits 2>$null | Select-Object -First 1) -split ',\s*'
  if ($c.Count -ge 9) { $info.gpu = [ordered]@{ nombre = $c[0]; marca = 'NVIDIA'; integrada = $false; sinDriver = $false; driver = $c[1]; vramMB = Num $c[2]; mhzMax = Num $c[3]; memMhzMax = Num $c[4]; pcieMax = "Gen $($c[5]) x$($c[6])"; vatiosDef = Num $c[7]; vbios = $c[8] } }
}
$puerta = (Get-CimInstance Win32_NetworkAdapterConfiguration -Filter 'IPEnabled=true' | Where-Object DefaultIPGateway | Select-Object -First 1).DefaultIPGateway | Select-Object -First 1
$info.puerta = $puerta
$discoNombre = @{}; foreach ($k in $info.discos) { $discoNombre["$($k.num)"] = $k.modelo }
$estado.discoNombre = $discoNombre; $estado.puerta = $puerta
$estado.info = $info | ConvertTo-Json -Depth 5 -Compress; try { $cf = Join-Path $estado.cacheDir 'info.json'; [IO.File]::WriteAllText("$cf.tmp", $estado.info); Move-Item "$cf.tmp" $cf -Force } catch {}
$estado.listos.Enqueue("fijos")
