# Shared helpers dot-sourced by the other scripts.

$RepoRoot = Split-Path $PSScriptRoot -Parent

function Find-Cdb {
    $candidates = @(
        "${env:ProgramFiles(x86)}\Windows Kits\10\Debuggers\x64\cdb.exe",
        "$env:ProgramFiles\Windows Kits\10\Debuggers\x64\cdb.exe"
    )
    foreach ($c in $candidates) { if (Test-Path $c) { return $c } }
    $cmd = Get-Command cdb.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    throw "cdb.exe not found. Install 'Debugging Tools for Windows' from the Windows SDK installer."
}

function Get-HostExe([string]$Configuration) {
    $exe = Join-Path $RepoRoot "out\$Configuration\Telemetry.Host.exe"
    if (-not (Test-Path $exe)) { throw "$exe not found - run .\build.ps1 first." }
    return $exe
}

function New-DumpPath([string]$Name) {
    $dir = Join-Path $RepoRoot 'dumps'
    New-Item -ItemType Directory -Force $dir | Out-Null
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $path = Join-Path $dir "$Name-$stamp.dmp"
    if ($path -match '\s') { throw "Dump path must not contain spaces: $path" }
    return $path
}
