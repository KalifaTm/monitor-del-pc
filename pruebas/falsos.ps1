# ---- PC INVENTADO: nada de esto toca Windows ----
function Pro($que) { [IO.File]::AppendAllText("$($estado.cacheDir)\..\cambios-falsos.txt", "$que`n") }
function Get-CimInstance($c, $n) {
  $cl = $(if ($PSBoundParameters.ContainsKey('c')) { $c } else { '' }); $todo = "$cl $args $n"
  $eq = $(if ([IO.File]::Exists("$($estado.herramientas)\lhm\equipo.txt")) { [IO.File]::ReadAllText("$($estado.herramientas)\lhm\equipo.txt").Trim() } else { '' })
  function Graf($n, $p, $d, $i = 'oem1.inf') { [pscustomobject]@{ Name = $n; PNPDeviceID = $p; DriverVersion = $d; InfFilename = $i; ConfigManagerErrorCode = 0; AdapterRAM = [uint32]4293918720 } }
  switch -Regex ($todo) {
    'Win32_ComputerSystem' { [pscustomobject]@{ PCSystemType = $(if ($eq -eq 'intel') { 2 } else { 1 }) }; break }
    'Win32_VideoController' { switch ($eq) { 'amd' { Graf 'AMD Radeon(TM) Graphics' 'PCI\VEN_1002&DEV_164E&FALSO\1' '31.0.1'; Graf 'AMD Radeon RX 7800 XT' 'PCI\VEN_1002&DEV_747E&FALSO\1' '31.0.2'; Graf 'Pantalla Virtual' 'ROOT\DISPLAY\0' '1' } 'intel' { Graf 'Intel(R) Iris(R) Xe Graphics' 'PCI\VEN_8086&DEV_9A49&FALSO\1' '31.0.3' } 'roto' { Graf 'Adaptador básico' 'PCI\VEN_10DE&DEV_2786&FALSO\1' '10.0' 'display.inf' } }; break }
    'Win32_Processor' { [pscustomobject]@{ Name = 'CPU Inventada 9000'; NumberOfCores = 6; MaxClockSpeed = 4000; L2CacheSize = 3072; L3CacheSize = 32768 }; break }
    'Win32_OperatingSystem' { [pscustomobject]@{ Caption = 'Windows Falso'; Version = '10.0.1'; BuildNumber = 19045; TotalVisibleMemorySize = 33554432; LastBootUpTime = (Get-Date).AddHours(-30); InstallDate = (Get-Date).AddYears(-1) }; break }
    'Win32_BaseBoard' { [pscustomobject]@{ Manufacturer = 'Placa'; Product = 'Falsa' }; break }
    'Win32_BIOS' { [pscustomobject]@{ Manufacturer = 'Bios'; SMBIOSBIOSVersion = 'F1' }; break }
    'Win32_PhysicalMemoryArray' { [pscustomobject]@{ MemoryDevices = 4 }; break }
    'Win32_PhysicalMemory' { 1..2 | % { [pscustomobject]@{ Capacity = 16GB; ConfiguredClockSpeed = 3200; Speed = 3200; PartNumber = "RAM$_"; BankLabel = 'P0'; DeviceLocator = "DIMM $_"; SMBIOSMemoryType = 26 } }; break }
    'Win32_DiskDrive' { 0..1 | % { [pscustomobject]@{ PNPDeviceID = "DISCO\$_"; Index = $_; Model = "Disco Inventado $_"; SerialNumber = "SN$_"; InterfaceType = 'SCSI' } }; break }
    'FailurePredictStatus' { 0..1 | % { [pscustomobject]@{ InstanceName = "DISCO\${_}_0"; PredictFailure = $false } }; break }
    'Win32_Service' { [pscustomobject]@{ Name = 'ServicioFalso'; DisplayName = 'Servicio Falso'; PathName = '"Z:\falso\serv.exe"'; State = 'Running'; StartMode = 'Auto'; StartName = 'LocalSystem' }; break }
    'Win32_Process' { 1..3 | % { [pscustomobject]@{ ProcessId = 1000 + $_; ParentProcessId = 4; Name = "falso$_.exe"; ExecutablePath = "Z:\falso\falso$_.exe"; CommandLine = "falso$_"; CreationDate = (Get-Date).AddHours(-1) } }; break }
  }
}
function Get-WinEvent {
  $h = $args | ? { $_ -is [hashtable] } | select -First 1; $t = "$($h.ProviderName) $($h.LogName) $($h.Id)"
  if ($t -match 'WER-SystemErrorReporting') { [pscustomobject]@{ Id = 1001; ProviderName = 'x'; TimeCreated = (Get-Date).AddDays(-3); Message = 'm'; Properties = @([pscustomobject]@{ Value = '0x00000133 (0x0)' }, [pscustomobject]@{ Value = 'Z:\x.dmp' }) } }
  elseif ($t -match '^disk') { [pscustomobject]@{ Id = 7; ProviderName = 'disk'; Level = 2; TimeCreated = (Get-Date).AddMinutes(-1); Message = 'El dispositivo \Device\Harddisk1\DR1 tiene un bloque defectuoso'; Properties = @() } }
  elseif ($t -match '6005') { [pscustomobject]@{ Id = 6005; ProviderName = 'EventLog'; TimeCreated = (Get-Date).AddHours(-30); Properties = @() } }
}
function Get-PhysicalDisk { 0..1 | % { [pscustomobject]@{ DeviceId = "$_"; FriendlyName = "Disco Inventado $_"; MediaType = 'SSD'; BusType = 'SATA'; Size = 500GB; HealthStatus = 'Healthy' } } }
function Get-Partition { [pscustomobject]@{ DriveLetter = 'Q'; DiskNumber = 0 } }
function Get-Process { }
function Get-ItemProperty { }
function Get-MpComputerStatus { [pscustomobject]@{ RealTimeProtectionEnabled = $true; AntivirusEnabled = $true; AMRunningMode = 'Normal'; AntivirusSignatureVersion = '1.2.3'; AntivirusSignatureLastUpdated = (Get-Date).AddHours(-5); QuickScanEndTime = (Get-Date).AddDays(-1); FullScanEndTime = $null } }
function Get-NetFirewallProfile { 'Domain','Private','Public' | % { [pscustomobject]@{ Name = $_; Enabled = $true } } }
function Get-NetTCPConnection { [pscustomobject]@{ LocalAddress = '0.0.0.0'; LocalPort = 5555; RemoteAddress = '0.0.0.0'; RemotePort = 0; State = 'Listen'; OwningProcess = 1001 } }
foreach ($n in 'Get-StorageReliabilityCounter','Get-ScheduledTask','Get-Service','Get-MpThreat','Get-MpThreatDetection','Get-NetUDPEndpoint','Get-SmbServerConfiguration','Get-Tpm','Get-LocalUser','Get-LocalGroupMember','Get-HotFix','Get-Disk','Get-BitLockerVolume','Get-NetConnectionProfile','Get-AuthenticodeSignature','Get-NetAdapterAdvancedProperty','Get-NetIPConfiguration','Get-DnsClientServerAddress','nvidia-smi','nvidia-smi.exe','powercfg.exe','powercfg','fsutil','Invoke-WebRequest','Delete-DeliveryOptimizationCache') { Set-Item "function:$n" { } }
foreach ($n in 'Set-ItemProperty','Remove-ItemProperty','Start-Process','Restart-NetAdapter','Set-NetAdapterAdvancedProperty','Set-DnsClientServerAddress','Clear-DnsClientCache','Clear-RecycleBin') { Set-Item "function:$n" ([scriptblock]::Create("Pro `"$n `$args`"")) }
