param(
    [ValidateSet('Install', 'Monitor', 'Start', 'Stop', 'Restore')][string]$Action,
    [string]$UserSid
)
$ErrorActionPreference = 'Stop'
$taskName = 'VPNDriveMapper-aTrustGuard'
$root = Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'VPNDriveMapper'
$scriptPath = Join-Path $root 'AtrustGuard.ps1'
$backupPath = Join-Path $root 'atrust-backup.xml'
$marker = [IO.Path]::ChangeExtension($scriptPath, '.installed')
$serviceNames = @('aTrustService', 'eaio_service')
$taskNames = @('eaio_watchdog_daily', 'Start-aTrustService-In-Login', 'Start-aTrustService-In-Runing')
$processNames = @('eaio_watchdog', 'eaio_service', 'eaio_agent', 'aTrustAgent', 'aTrustXtunnel')
$validRoots = @(
    (Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Sangfor\aTrust\'),
    (Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'Sangfor\aTrust\'),
    (Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'sangfor\EAIO\')
)

function Test-VendorPath([string]$Path) {
    foreach ($dir in $validRoots) { if ($Path.StartsWith($dir, [StringComparison]::OrdinalIgnoreCase)) { return $true } }
    return $false
}

function Enter-Gate($Mutex, [int]$Timeout) {
    try { return $Mutex.WaitOne($Timeout) }
    catch [Threading.AbandonedMutexException] { return $true }
}

function Get-VendorTasks {
    Get-ScheduledTask | Where-Object {
        $_.TaskName -in $taskNames -and @($_.Actions | Where-Object { Test-VendorPath ($_.Execute.Trim('"').Replace('/', '\')) }).Count -gt 0
    }
}

function Save-Originals {
    $state = if (Test-Path -LiteralPath $backupPath) { Import-Clixml -LiteralPath $backupPath } else {
        @{ Services = @(); Tasks = @(); Runs = @() }
    }
    foreach ($name in $serviceNames) {
        $service = Get-Service -Name $name -ErrorAction SilentlyContinue
        if ($service -and $name -notin @($state.Services.Name)) {
            $state.Services += @{ Name = $name; Startup = "$($service.StartType)" }
        }
    }
    foreach ($task in @(Get-VendorTasks)) {
        if ($task.TaskName -notin @($state.Tasks.Name)) {
            $state.Tasks += @{ Name = $task.TaskName; Path = $task.TaskPath; Xml = (Export-ScheduledTask -TaskName $task.TaskName -TaskPath $task.TaskPath) }
        }
    }
    if ($UserSid) {
        $run = "Registry::HKEY_USERS\$UserSid\Software\Microsoft\Windows\CurrentVersion\Run"
        if ($run -notin @($state.Runs.Path)) {
            $value = Get-ItemProperty -LiteralPath $run -Name aTrustTray -ErrorAction SilentlyContinue
            $state.Runs += @{ Path = $run; Value = $value.aTrustTray }
        }
    }
    $state | Export-Clixml -LiteralPath $backupPath
    return $state
}

function Disable-RecoveryTasks {
    foreach ($task in @(Get-VendorTasks)) {
        Disable-ScheduledTask -TaskName $task.TaskName -TaskPath $task.TaskPath | Out-Null
        Stop-ScheduledTask -TaskName $task.TaskName -TaskPath $task.TaskPath -ErrorAction SilentlyContinue
    }
}

function Disable-Idle {
    # Save newly recreated vendor tasks before touching them.
    $state = Save-Originals
    Disable-RecoveryTasks
    foreach ($name in $serviceNames) {
        $service = Get-Service -Name $name -ErrorAction SilentlyContinue
        if (-not $service) { continue }
        Set-Service -Name $name -StartupType Disabled
        if ($service.Status -ne 'Stopped' -and $service.CanStop) { Stop-Service -Name $name }
    }
    foreach ($name in $processNames) {
        foreach ($process in @(Get-Process -Name $name -ErrorAction SilentlyContinue)) {
            if ($null -eq $process) { continue }
            if (-not $process.Path -or -not (Test-VendorPath $process.Path)) { throw "Cannot verify process path: $name" }
            Stop-Process -Id $process.Id -Force
        }
    }
    foreach ($name in $serviceNames) {
        if (Get-Service -Name $name -ErrorAction SilentlyContinue) { Set-Service -Name $name -StartupType Disabled }
    }
    foreach ($run in $state.Runs) {
        if (Test-Path -LiteralPath $run.Path) { Remove-ItemProperty -LiteralPath $run.Path -Name aTrustTray -ErrorAction SilentlyContinue }
    }
}

function Start-Services {
    foreach ($name in @('eaio_service', 'aTrustService')) {
        if (-not (Get-Service -Name $name -ErrorAction SilentlyContinue)) { continue }
        Set-Service -Name $name -StartupType Manual
        Start-Service -Name $name
        # This does not stop a running service, and prevents next-boot autostart.
        Set-Service -Name $name -StartupType Disabled
    }
}

$gate = $null
try {
    if ($Action -ne 'Monitor') {
        $gate = New-Object Threading.Mutex($false, 'Global\VPNDriveMapper-aTrustActions')
        if (-not (Enter-Gate $gate 30000)) { $gate.Dispose(); $gate = $null; throw 'Another aTrust operation is running.' }
    }
    if ($Action -eq 'Install') {
        if (-not (Get-Service -Name aTrustService -ErrorAction SilentlyContinue)) { throw 'aTrust is not installed.' }
        if (Test-Path -LiteralPath $root) {
            if ((Get-Item -LiteralPath $root).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Installation directory is a link.' }
            $owner = (Get-Acl -LiteralPath $root).GetOwner([Security.Principal.SecurityIdentifier]).Value
            if ($owner -notin @('S-1-5-18','S-1-5-32-544')) { throw 'Installation directory is not administrator-owned.' }
            foreach ($file in Get-ChildItem -LiteralPath $root -Force) {
                if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Installation directory contains a link.' }
            }
        }
        New-Item -ItemType Directory -Path $root -Force | Out-Null
        # SYSTEM must never execute a task script writable by ordinary users.
        $acl = New-Object Security.AccessControl.DirectorySecurity
        $acl.SetAccessRuleProtection($true, $false)
        foreach ($entry in @(@('S-1-5-18','FullControl'), @('S-1-5-32-544','FullControl'), @('S-1-5-32-545','ReadAndExecute'))) {
            $sid = New-Object Security.Principal.SecurityIdentifier($entry[0])
            $acl.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule($sid, $entry[1], 'ContainerInherit,ObjectInherit', 'None', 'Allow')))
        }
        $acl.SetOwner((New-Object Security.Principal.SecurityIdentifier('S-1-5-32-544')))
        Set-Acl -LiteralPath $root -AclObject $acl
        if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) { Stop-ScheduledTask -TaskName $taskName }
        if ($PSCommandPath -ne $scriptPath) { Copy-Item -LiteralPath $PSCommandPath -Destination $scriptPath -Force }
        $null = Save-Originals
        $exe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
        $args = '-NoProfile -ExecutionPolicy Bypass -File "{0}" -Action Monitor' -f $scriptPath
        $actionSpec = New-ScheduledTaskAction -Execute $exe -Argument $args
        $principal = New-ScheduledTaskPrincipal -UserId SYSTEM -LogonType ServiceAccount -RunLevel Highest
        $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew
        Register-ScheduledTask -TaskName $taskName -Action $actionSpec -Trigger (New-ScheduledTaskTrigger -AtStartup) -Principal $principal -Settings $settings -Force | Out-Null
        New-Item -ItemType File -Path $marker -Force | Out-Null
        Start-ScheduledTask -TaskName $taskName
    } elseif ($Action -eq 'Monitor') {
        $mutex = New-Object Threading.Mutex($false, 'Global\VPNDriveMapper-aTrustGuard')
        if (-not (Enter-Gate $mutex 0)) { $mutex.Dispose(); exit 0 }
        try {
            $wasActive = $false
            while ($true) {
                $gate = New-Object Threading.Mutex($false, 'Global\VPNDriveMapper-aTrustActions')
                $locked = $false
                try {
                    $locked = Enter-Gate $gate 30000
                    if (-not $locked) { continue }
                    $active = @(Get-Process -Name aTrustTray -ErrorAction SilentlyContinue).Count -gt 0
                    $lease = Join-Path $root 'start-lease'
                    $starting = (Test-Path $lease) -and (Get-Item $lease).LastWriteTimeUtc -gt [DateTime]::UtcNow.AddSeconds(-90)
                    if ($active) {
                        if (-not $wasActive -or (Get-Service aTrustService).Status -ne 'Running') { Start-Services }
                        $null = Save-Originals
                        Disable-RecoveryTasks
                        foreach ($name in $serviceNames) {
                            if (Get-Service -Name $name -ErrorAction SilentlyContinue) { Set-Service -Name $name -StartupType Disabled }
                        }
                    } elseif (-not $starting) { Disable-Idle }
                    $wasActive = $active
                } catch { $_ | Out-String | Set-Content -LiteralPath (Join-Path $root 'guard.log') }
                finally { if ($locked) { $gate.ReleaseMutex() }; $gate.Dispose(); $gate = $null }
                Start-Sleep -Seconds 15
            }
        } finally { $mutex.ReleaseMutex(); $mutex.Dispose() }
    } elseif ($Action -eq 'Start') {
        New-Item -ItemType File -Path (Join-Path $root 'start-lease') -Force | Out-Null
        Start-Services
    } elseif ($Action -eq 'Stop') {
        if (Get-Process -Name aTrustTray -ErrorAction SilentlyContinue) { throw 'Exit the aTrust tray client first.' }
        Remove-Item -LiteralPath (Join-Path $root 'start-lease') -ErrorAction SilentlyContinue
        Disable-Idle
    } elseif ($Action -eq 'Restore') {
        Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
        Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
        $state = Import-Clixml -LiteralPath $backupPath
        foreach ($service in $state.Services) { Set-Service -Name $service.Name -StartupType $service.Startup }
        foreach ($task in $state.Tasks) { Register-ScheduledTask -TaskName $task.Name -TaskPath $task.Path -Xml $task.Xml -Force | Out-Null }
        foreach ($run in $state.Runs) {
            if ($run.Value -and (Test-Path -LiteralPath $run.Path)) { Set-ItemProperty -LiteralPath $run.Path -Name aTrustTray -Value $run.Value }
        }
        Remove-Item -LiteralPath $marker -ErrorAction SilentlyContinue
    }
} catch {
    if (Test-Path -LiteralPath $root) { $_ | Out-String | Set-Content -LiteralPath (Join-Path $root 'guard.log') }
    exit 1
} finally {
    if ($gate) { $gate.ReleaseMutex(); $gate.Dispose() }
}
