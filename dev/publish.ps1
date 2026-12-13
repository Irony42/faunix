<#
.SYNOPSIS
    Builds a self-contained Faunix in dist\Faunix, ready to copy anywhere (no .NET install needed).

.DESCRIPTION
    - dotnet publish, Release, win-x64, self-contained.
    - Copies ffmpeg.exe into dist\Faunix\ffmpeg\ (Faunix looks there first), when one is given or found.
    - Keeps only the win-x64 build of libvlc.
    - Runs the tests first unless -SkipTests.

.EXAMPLE
    .\dev\publish.ps1 -Ffmpeg 'C:\tools\ffmpeg\bin\ffmpeg.exe'
#>
param(
    [string]$Ffmpeg,
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'dist\Faunix'

if (-not $SkipTests) {
    dotnet test (Join-Path $root 'Faunix.slnx') --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed: nothing published.' }
}

if (Test-Path $out) { Remove-Item -Recurse -Force $out }

dotnet publish (Join-Path $root 'src\Faunix.App\Faunix.App.csproj') `
    -c Release -r win-x64 --self-contained true -o $out --nologo -v q `
    -p:DebugType=none -p:GenerateDocumentationFile=false
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

# libvlc: only the x64 build is used.
foreach ($arch in 'win-x86', 'win-arm64') {
    $dir = Join-Path $out "libvlc\$arch"
    if (Test-Path $dir) { Remove-Item -Recurse -Force $dir }
}

# ffmpeg: the given one, else the first on PATH.
if (-not $Ffmpeg) {
    $found = Get-Command ffmpeg.exe -ErrorAction SilentlyContinue
    if ($found) { $Ffmpeg = $found.Source }
}
if ($Ffmpeg -and (Test-Path $Ffmpeg)) {
    $target = Join-Path $out 'ffmpeg'
    New-Item -ItemType Directory -Force $target | Out-Null
    Copy-Item $Ffmpeg (Join-Path $target 'ffmpeg.exe')
    Write-Output "ffmpeg copied from $Ffmpeg"
} else {
    Write-Warning 'No ffmpeg found: thumbnails and export will ask for it in the settings.'
}

# Licences travel with the build.
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $out 'LICENSE.txt')
Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.md') (Join-Path $out 'THIRD-PARTY-NOTICES.md')

$size = (Get-ChildItem -Recurse -File $out | Measure-Object Length -Sum).Sum / 1MB
Write-Output ("Published to {0} ({1:N0} MB)" -f $out, $size)
