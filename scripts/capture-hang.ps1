<#
.SYNOPSIS
    Takes one or more full dumps of a running (hung / spinning / leaking) process.

.DESCRIPTION
    Either starts the scenario itself (-Scenario) or attaches to an existing
    process (-ProcessId). Attaches non-invasively (cdb -pv), so the process is
    only suspended while the dump is written.

.EXAMPLE
    .\scripts\capture-hang.ps1 -Scenario deadlock -DelaySeconds 6
    .\scripts\capture-hang.ps1 -Scenario high-cpu -DelaySeconds 6 -Count 2 -IntervalSeconds 3
    .\scripts\capture-hang.ps1 -Scenario memory-leak -DelaySeconds 5 -Count 3 -IntervalSeconds 20
    .\scripts\capture-hang.ps1 -ProcessId 1234
#>
param(
    [string]$Scenario,
    [int]$ProcessId,
    [string]$Configuration = 'Release',
    [int]$DelaySeconds = 6,
    [int]$Count = 1,
    [int]$IntervalSeconds = 10,
    [switch]$KeepRunning
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\common.ps1"

if (-not $Scenario -and -not $ProcessId) { throw 'Specify -Scenario or -ProcessId.' }

$cdb = Find-Cdb
$started = $null

if (-not $ProcessId) {
    $exe = Get-HostExe $Configuration
    # Run forever so the process is still alive when we dump it.
    $started = Start-Process -FilePath $exe -ArgumentList @($Scenario, '--duration', '0') -PassThru -NoNewWindow
    $ProcessId = $started.Id
    Write-Host "Started $Scenario as PID $ProcessId, waiting $DelaySeconds s..."
    Start-Sleep -Seconds $DelaySeconds
}

$name = if ($Scenario) { $Scenario } else { "pid$ProcessId" }

for ($i = 1; $i -le $Count; $i++) {
    if ($started -and $started.HasExited) { Write-Host 'Process has exited.' -ForegroundColor Yellow; break }
    $dump = New-DumpPath "$name-hang$i"
    Write-Host "[$i/$Count] dumping PID $ProcessId -> $dump"
    # -pv: non-invasive attach. qd: detach without killing.
    & $cdb -pv -p $ProcessId -c ".dump /ma $dump; qd" 2>&1 | Where-Object { $_ -match 'Dump successfully|error|Error' }
    if ($i -lt $Count) { Start-Sleep -Seconds $IntervalSeconds }
}

if ($started -and -not $KeepRunning -and -not $started.HasExited) {
    Stop-Process -Id $ProcessId -Force
    Write-Host "Stopped PID $ProcessId."
}
