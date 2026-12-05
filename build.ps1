<#
.SYNOPSIS
    Builds SignalCore.dll (C++/CMake) and Telemetry.Host (C#) into out\<Configuration>.

.EXAMPLE
    .\build.ps1                    # Release (optimised, with PDBs) - what the exercises assume
    .\build.ps1 -Configuration Debug
#>
param(
    [ValidateSet('Release', 'Debug')][string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

function Find-CMake {
    $cmd = Get-Command cmake.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $vswhere) {
        $vs = & $vswhere -latest -products * -property installationPath
        $c = Join-Path $vs 'Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe'
        if (Test-Path $c) { return $c }
    }
    $clion = Get-ChildItem "$env:ProgramFiles\JetBrains\CLion*\bin\cmake\win\x64\bin\cmake.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($clion) { return $clion.FullName }
    throw 'cmake not found (install the "C++ CMake tools" VS component or add cmake to PATH).'
}

$cmake = Find-CMake
Write-Host "== native (cmake: $cmake)" -ForegroundColor Cyan
& $cmake -S "$root\native" -B "$root\build\native" -G 'Visual Studio 17 2022' -A x64
if ($LASTEXITCODE) { throw 'cmake configure failed' }
& $cmake --build "$root\build\native" --config $Configuration
if ($LASTEXITCODE) { throw 'native build failed' }

Write-Host '== managed' -ForegroundColor Cyan
dotnet build "$root\managed\Telemetry.Host\Telemetry.Host.csproj" -c $Configuration
if ($LASTEXITCODE) { throw 'managed build failed' }

Write-Host "`nOutput: $root\out\$Configuration" -ForegroundColor Green
Get-ChildItem "$root\out\$Configuration" -Include *.exe, *.dll, *.pdb -Recurse | Select-Object Name, Length | Format-Table -AutoSize
