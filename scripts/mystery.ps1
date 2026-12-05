<#
.SYNOPSIS
    Capstone exercise: crashes a randomly chosen scenario and hands you an
    anonymous dump. Diagnose it, then check your answer with -Reveal.

.EXAMPLE
    .\scripts\mystery.ps1            # produces dumps\mystery-<n>.dmp
    .\scripts\mystery.ps1 -Reveal 3  # shows which scenario mystery-3 was
#>
param([int]$Reveal)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\common.ps1"

$answers = Join-Path $RepoRoot 'dumps\.mystery-answers'

if ($Reveal) {
    $line = Get-Content $answers -ErrorAction SilentlyContinue | Where-Object { $_ -like "$Reveal=*" }
    if (-not $line) { throw "No mystery #$Reveal recorded." }
    $encoded = $line.Split('=', 2)[1]
    $name = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($encoded))
    Write-Host "mystery-$Reveal was scenario: $name   (see SOLUTIONS.md)"
    return
}

$crashScenarios = @(
    'native-av', 'cpp-exception', 'native-stackoverflow', 'managed-nre', 'managed-stackoverflow',
    'async-void', 'callback-gc', 'struct-mismatch', 'heap-corruption', 'use-after-free'
)
$scenario = Get-Random -InputObject $crashScenarios
$n = 1 + @(Get-Content $answers -ErrorAction SilentlyContinue).Count

Write-Host "Running mystery #$n (console output hidden)..."
& "$PSScriptRoot\capture-crash.ps1" $scenario *> $null

$dumps = Get-ChildItem (Join-Path $RepoRoot 'dumps') -Filter "$scenario-*.dmp" | Sort-Object LastWriteTime -Descending
if (-not $dumps) { throw 'The scenario did not produce a dump - run it again.' }
$target = Join-Path $RepoRoot "dumps\mystery-$n.dmp"
Move-Item $dumps[0].FullName $target
$dumps | Select-Object -Skip 1 | Where-Object { $_.LastWriteTime -gt (Get-Date).AddMinutes(-2) } | Remove-Item

Add-Content $answers "$n=$([Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($scenario)))"
Write-Host "Your dump: $target" -ForegroundColor Green
Write-Host "When done: .\scripts\mystery.ps1 -Reveal $n"
