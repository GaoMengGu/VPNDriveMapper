$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot '..\Scripts\AtrustGuard.ps1'
$tokens = $null; $errors = $null
$ast = [Management.Automation.Language.Parser]::ParseFile($script, [ref]$tokens, [ref]$errors)
if ($errors.Count) { throw 'Guard script syntax error' }
# Load function definitions only. Never execute the installer or real service actions.
$ast.FindAll({ param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] }, $false) |
    ForEach-Object { Invoke-Expression $_.Extent.Text }
$root = Join-Path ([IO.Path]::GetTempPath()) ('VPNDriveMapper-guard-test-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $root | Out-Null
$backupPath = Join-Path $root 'backup.xml'
$UserSid = $null
$serviceNames = @('aTrustService', 'eaio_service')
$processNames = @('aTrustXtunnel')
$validRoots = @('C:\Program Files (x86)\Sangfor\aTrust\')
$script:disabled = @(); $script:killed = @(); $script:taskEnabled = $true; $script:started = @()
function Get-Service { param($Name) [pscustomobject]@{ Name=$Name; StartType='Automatic'; Status='Running'; CanStop=$true } }
function Get-VendorTasks { [pscustomobject]@{ TaskName='eaio_watchdog_daily'; TaskPath='\' } }
function Export-ScheduledTask { param($TaskName, $TaskPath) '<Task><Settings><Enabled>true</Enabled></Settings></Task>' }
function Disable-ScheduledTask { param($TaskName, $TaskPath) $script:taskEnabled=$false }
function Stop-ScheduledTask { param($TaskName, $TaskPath, $ErrorAction) }
function Set-Service { param($Name, $StartupType) $script:disabled += "$Name=$StartupType" }
function Stop-Service { param($Name) }
function Start-Service { param($Name) $script:started += $Name }
function Get-Process { param($Name, $ErrorAction) [pscustomobject]@{ Id=42; Path='C:\Program Files (x86)\Sangfor\aTrust\aTrustXtunnel.exe' } }
function Stop-Process { param($Id, [switch]$Force) $script:killed += $Id }
try {
    Disable-Idle
    Disable-Idle
    $state = Import-Clixml -LiteralPath $backupPath
    if ($state.Services.Count -ne 2 -or $state.Tasks.Count -ne 1) { throw 'Repeated cleanup must retain one original backup per item' }
    if ($script:taskEnabled -or $script:disabled -notcontains 'aTrustService=Disabled' -or $script:killed.Count -ne 2) { throw 'Idle cleanup did not disable tasks/services and clean processes' }
    if (Test-VendorPath 'C:\Program Files (x86)\Sangfor\aTrustOther\fake.exe') { throw 'Path boundary bypass' }
    $beforeStartKills = $script:killed.Count
    Start-Services
    if ($script:started -notcontains 'aTrustService' -or $script:started -notcontains 'eaio_service' -or $script:killed.Count -ne $beforeStartKills) { throw 'An explicit user session must start services without killing it' }
    function Get-Service { param($Name) return $null }
    function Get-Process { param($Name, $ErrorAction) return $null }
    $beforeMissingServices = $script:disabled.Count
    Disable-Idle
    if ($script:disabled.Count -ne $beforeMissingServices) { throw 'Missing services must be skipped' }
    Write-Output 'aTrust guard tests passed (mocked Windows actions).'
} finally { Remove-Item -LiteralPath $root -Recurse -Force }
