<#
.SYNOPSIS
    Publishes VNTextPatch for the specified platform.
.PARAMETER Platform
    Target platform (e.g. win-x64, linux-x64, browser-wasm). Default: win-x64.
.EXAMPLE
    .\publish.ps1 linux-x64
    .\publish.ps1 -Platform browser-wasm
#>
param(
    [string]$Platform = "win-x64"
)

$ErrorActionPreference = 'Stop'
# Disable .NET telemetry
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"

# Resolve the current branch. GitHub Actions checks out commits in detached
# HEAD state, so use its source branch/ref variables as a fallback.
$branch = (& git branch --show-current 2>$null | Out-String).Trim()
if ([string]::IsNullOrWhiteSpace($branch)) {
    if (-not [string]::IsNullOrWhiteSpace($env:GITHUB_HEAD_REF)) {
        $branch = $env:GITHUB_HEAD_REF
    }
    elseif (-not [string]::IsNullOrWhiteSpace($env:GITHUB_REF_NAME)) {
        $branch = $env:GITHUB_REF_NAME
    }
    else {
        $branch = "detached"
    }
}

# Keep the branch identifier safe for use in a directory name.
$branch = $branch -replace '[^A-Za-z0-9._-]+', '-'
$branch = $branch.Trim('-')
if ([string]::IsNullOrWhiteSpace($branch)) {
    $branch = "detached"
}

$outputName = "VNTextPatch-$Platform-$branch"
$outputDir = Join-Path "Build" $outputName
$csprojPath = Join-Path "VNTextPatch" "VNTextPatch.csproj"

Write-Host "Git ref: $branch"
Write-Host "Output directory: $outputDir"

# Clean previous build outputs (bin and obj) and this publish destination.
$dirsToRemove = Get-ChildItem -Path . -Recurse -Directory -Force -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -eq 'bin' -or $_.Name -eq 'obj' }

Write-Host "Cleaning old directories"
Remove-Item $outputDir -Recurse -Force -ErrorAction SilentlyContinue
foreach ($dir in $dirsToRemove) {
    if (Test-Path $dir.FullName) {
        Remove-Item $dir.FullName -Recurse -Force -ErrorAction SilentlyContinue
    }
}

# Find the latest version tag reachable from this commit.
$tag = & git describe --tags --abbrev=0 --match="v[0-9]*" 2>$null
if (-not $tag) {
    $tag = "v1.0.0"
}

# Remove the "v" prefix
$version = $tag.TrimStart('v')
# Removes any suffix after the first "-"
$version = ($version -split '-', 2)[0]

$publishArgs = @(
    'publish'
    $csprojPath
    '-c', 'Release'
    '-r', $Platform
    '-o', $outputDir
    '-p:Version=' + $version
    '-p:AssemblyVersion=' + $version + '.0'
    '-p:FileVersion=' + $version + '.0'
    '-p:InformationalVersion=' + $tag
)

if ($Platform -ne 'browser-wasm') {
    $publishArgs += @('--self-contained', 'true')
    $publishArgs += @('-p:PublishSingleFile=true')
}

Write-Host "Publishing for platform: $Platform"
dotnet @publishArgs
