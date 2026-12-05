<#
.SYNOPSIS
    Configures Windows Error Reporting to write a full dump whenever
    Telemetry.Host.exe crashes - the way you would collect dumps in production.
    Requires an elevated (Administrator) PowerShell.

.EXAMPLE
    .\scripts\enable-wer-localdumps.ps1           # enable
    .\scripts\enable-wer-localdumps.ps1 -Disable  # remove
#>
param([switch]$Disable)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\common.ps1"

$key = 'HKLM:\SOFTWARE\Microsoft\Windows\Windows Error Reporting\LocalDumps\Telemetry.Host.exe'

if ($Disable) {
    Remove-Item $key -ErrorAction SilentlyContinue
    Write-Host "Removed $key"
    return
}

$dir = Join-Path $RepoRoot 'dumps\wer'
New-Item -ItemType Directory -Force $dir | Out-Null
New-Item -Force $key | Out-Null
New-ItemProperty $key -Name DumpFolder -PropertyType ExpandString -Value $dir -Force | Out-Null
New-ItemProperty $key -Name DumpType   -PropertyType DWord -Value 2 -Force | Out-Null   # 2 = full dump
New-ItemProperty $key -Name DumpCount  -PropertyType DWord -Value 20 -Force | Out-Null
Write-Host "WER LocalDumps enabled: crashes of Telemetry.Host.exe will be written to $dir"
