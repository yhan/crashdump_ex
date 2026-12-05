<#
.SYNOPSIS
    Runs a scenario and writes a full memory dump when it crashes.

.DESCRIPTION
    Two collectors are armed at the same time, because no single one sees every
    kind of crash in a mixed managed/native process:

      * cdb (native debugger) - catches second-chance exceptions, __fastfail
        (c0000409), heap corruption (c0000374) and stack overflows (c00000fd).
      * the .NET runtime's createdump (DOTNET_DbgEnableMiniDump) - catches
        fatal errors raised by the CLR itself ("Fatal error. 0xC0000005",
        "A callback was made on a garbage collected delegate", ...). The CLR
        terminates the process directly in those cases, so an attached native
        debugger never gets a crash event.

    Whichever fires first writes dumps\<scenario>-<timestamp>[-createdump].dmp.

    By default first-chance access violations are ignored (the CLR converts
    some into NullReferenceException). -FirstChance breaks at the very first
    AV instead - the faulting instruction before any handler ran.

.EXAMPLE
    .\scripts\capture-crash.ps1 native-av
    .\scripts\capture-crash.ps1 native-av -FirstChance
#>
param(
    [Parameter(Mandatory, Position = 0)][string]$Scenario,
    [string]$Configuration = 'Release',
    [switch]$FirstChance,
    [string[]]$AppArgs = @()
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\common.ps1"

$cdb = Find-Cdb
$exe = Get-HostExe $Configuration
$dump = New-DumpPath $Scenario
$clrDump = $dump -replace '\.dmp$', '-createdump.dmp'

# --- collector 1: the runtime's createdump
$env:DOTNET_DbgEnableMiniDump = '1'
$env:DOTNET_DbgMiniDumpType = '4'          # 4 = full
$env:DOTNET_DbgMiniDumpName = $clrDump

# --- collector 2: cdb. Commands go through a file to avoid quoting problems.
$cmdFile = [IO.Path]::GetTempFileName()
$lines = @()
if (-not $FirstChance) { $lines += 'sxd av' }
$lines += @(
    'g',
    '.lastevent',
    '.echo ===== writing dump =====',
    ".dump /ma $dump",
    'q'
)
$lines | Set-Content -Encoding ascii $cmdFile

Write-Host "scenario : $Scenario"
Write-Host "dump     : $dump  (debugger)"
Write-Host "           $clrDump  (createdump)"
Write-Host ''

$ErrorActionPreference = 'Continue'   # the app writes to stderr when it dies; don't treat that as a script error
try {
    # -G: don't stop at process exit, so a clean (or CLR-terminated) run simply ends.
    & $cdb -G -cf $cmdFile $exe $Scenario @AppArgs 2>&1 |
        Where-Object { $_ -notmatch '^(ModLoad|NatVis script|>>>>>>>|\s+---->)' }
} finally {
    Remove-Item $cmdFile -ErrorAction SilentlyContinue
    Remove-Item Env:DOTNET_DbgEnableMiniDump, Env:DOTNET_DbgMiniDumpType, Env:DOTNET_DbgMiniDumpName -ErrorAction SilentlyContinue
}

$written = @($dump, $clrDump) | Where-Object { Test-Path $_ }
if ($written) {
    foreach ($d in $written) { Write-Host "`nDump written: $d" -ForegroundColor Green }
    Write-Host "Open with:  windbgx -z <dump>   (or File > Open dump file in WinDbg)"
} else {
    Write-Host "`nProcess exited without a crash - no dump written." -ForegroundColor Yellow
}
