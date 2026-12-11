# Build octans_core.dll directly from the untouched upstream Octans/ sources.
# Usage:
#   powershell -ExecutionPolicy Bypass -File .\KeyStats.Windows\scripts\build-octans-dll.ps1
# Optional:
#   -OctansDir <path>  -OutputPath <dll path>  -DebugBuild

param(
    [string]$OctansDir = "",
    [string]$OutputPath = "",
    [switch]$DebugBuild
)

$ErrorActionPreference = "Stop"

$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$KeyStatsWinDir = Split-Path -Parent $ScriptDir
$RepoRoot = Split-Path -Parent $KeyStatsWinDir

if ([string]::IsNullOrWhiteSpace($OctansDir)) {
    $OctansDir = Join-Path $RepoRoot "Octans"
}
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $KeyStatsWinDir "native\octans\bin\x64\octans_core.dll"
}

$BridgeSource = Join-Path $KeyStatsWinDir "native\octans\octans_bridge.c"

if (-not (Test-Path (Join-Path $OctansDir "include\octans_core.h"))) {
    throw "Octans source directory not found or invalid: $OctansDir"
}
if (-not (Test-Path $BridgeSource)) {
    throw "Bridge source not found: $BridgeSource"
}

function Find-ClangBin {
    $cmd = Get-Command clang.exe -ErrorAction SilentlyContinue
    if ($cmd) {
        return Split-Path $cmd.Source -Parent
    }
    $pkgRoot = Get-ChildItem "$env:LOCALAPPDATA\Microsoft\WinGet\Packages\MartinStorsjo.LLVM-MinGW.UCRT*" -Directory -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($pkgRoot) {
        $clangExe = Get-ChildItem $pkgRoot.FullName -Filter "clang.exe" -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($clangExe) {
            return $clangExe.DirectoryName
        }
    }
    throw "clang.exe not found in PATH or WinGet LLVM-MinGW packages."
}

function Resolve-UpstreamSources {
    param([string]$Root)
    # Parse $coreSources and $engineSources from upstream build.ps1 so future upstream additions
    # are picked up automatically; fall back to scanning core/*.c and engine/*.c if needed.
    $upstreamBuild = Join-Path $Root "build.ps1"
    $sources = New-Object System.Collections.Generic.List[string]
    if (Test-Path $upstreamBuild) {
        $content = Get-Content -Raw $upstreamBuild
        foreach ($varName in @("coreSources", "engineSources")) {
            $pattern = '\$' + $varName + '\s*=\s*@\(([\s\S]*?)\)'
            $match = [regex]::Match($content, $pattern)
            if ($match.Success) {
                $relMatches = [regex]::Matches($match.Groups[1].Value, '"([^"]+\.c)"')
                foreach ($m in $relMatches) {
                    $full = Join-Path $Root $m.Groups[1].Value
                    if (Test-Path $full) {
                        $sources.Add($full)
                    }
                }
            }
        }
    }

    if ($sources.Count -eq 0) {
        Get-ChildItem -Path (Join-Path $Root "core") -Filter "*.c" | Sort-Object Name | ForEach-Object { $sources.Add($_.FullName) }
        Get-ChildItem -Path (Join-Path $Root "engine") -Filter "*.c" | Sort-Object Name | ForEach-Object { $sources.Add($_.FullName) }
    }

    return $sources.ToArray()
}

$binDir = Find-ClangBin
if (-not ($env:PATH -split ";" | Where-Object { $_ -eq $binDir })) {
    $env:PATH = "$binDir;$env:PATH"
}
Write-Host "Using clang toolchain: $binDir" -ForegroundColor Cyan

$sources = Resolve-UpstreamSources -Root $OctansDir
if ($sources.Count -eq 0) {
    throw "No Octans core/engine C sources found in $OctansDir"
}
Write-Host "Compiling $($sources.Count) upstream C sources + octans_bridge.c..." -ForegroundColor Cyan

$outDir = Split-Path -Parent $OutputPath
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$includeDir = Join-Path $OctansDir "include"
$compatIncludeDir = Join-Path $KeyStatsWinDir "native\octans\compat"
$backendLibs = @("-lhid", "-lsetupapi", "-lcfgmgr32", "-ladvapi32", "-lole32", "-luuid")

$clangArgs = @(
    "-std=c11",
    "-shared",
    "-Wall", "-Wextra",
    "-I$compatIncludeDir",
    "-I$includeDir",
    "-ffunction-sections", "-fdata-sections"
)
if ($DebugBuild) {
    $clangArgs += @("-O0", "-g")
} else {
    $clangArgs += @("-Os", "-Wl,--gc-sections", "-Wl,-s")
}

$clangArgs += @("-static-libgcc")
$clangArgs += $sources
$clangArgs += @($BridgeSource, "-o", $OutputPath)
$clangArgs += $backendLibs

& clang @clangArgs
if ($LASTEXITCODE -ne 0) {
    throw "Failed to compile $OutputPath"
}

$dllItem = Get-Item $OutputPath
Write-Host ("Built {0} ({1:N0} bytes / {2} KB)" -f $dllItem.FullName, $dllItem.Length, [math]::Round($dllItem.Length / 1024.0, 1)) -ForegroundColor Green

# Verify PE imports have no third-party or MinGW runtime DLL dependencies
$objdump = Get-Command llvm-objdump.exe -ErrorAction SilentlyContinue
if (-not $objdump) {
    $objdump = Get-Command objdump.exe -ErrorAction SilentlyContinue
}
if ($objdump) {
    $imports = & $objdump.Source -p $OutputPath | Select-String "DLL Name:"
    Write-Host "PE DLL imports:" -ForegroundColor Yellow
    $imports | ForEach-Object { Write-Host ("  " + $_.Line.Trim()) }
    if ($imports -match "libgcc|libstdc\+\+|libwinpthread|ws2_32|winhttp|wininet") {
        throw "Forbidden runtime or network DLL imported by $OutputPath!"
    }
    Write-Host "Import table check passed (Windows system DLLs only)." -ForegroundColor Green
} else {
    Write-Host "Warning: objdump/llvm-objdump not found; skipped import table check." -ForegroundColor Yellow
}
