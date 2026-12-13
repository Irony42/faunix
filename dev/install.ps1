<#
.SYNOPSIS
    Installs the published Faunix for the current user and adds it to the Start menu.

.DESCRIPTION
    - Mirrors dist\Faunix (built by dev\publish.ps1) into %LOCALAPPDATA%\Programs\Faunix.
    - Creates the "Faunix" shortcut in the user's Start menu.
    - Settings, journal and thumbnails stay in %LOCALAPPDATA%\Faunix: neither install nor
      -Uninstall touches them.
    Run it from a normal PowerShell window: a sandboxed or packaged shell may write %LOCALAPPDATA%
    to a private copy that Windows does not see.

.EXAMPLE
    .\dev\publish.ps1 -Ffmpeg 'C:\tools\ffmpeg\bin\ffmpeg.exe'; .\dev\install.ps1

.EXAMPLE
    .\dev\install.ps1 -Uninstall
#>
param(
    [string]$Source,
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $Source) { $Source = Join-Path $root 'dist\Faunix' }
$dest = Join-Path $env:LOCALAPPDATA 'Programs\Faunix'
$exe = Join-Path $dest 'Faunix.exe'
$marker = '.faunix-install'
$lnk = Join-Path ([Environment]::GetFolderPath('Programs')) 'Faunix.lnk'

$running = Get-Process Faunix -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path.StartsWith($dest + '\', [StringComparison]::OrdinalIgnoreCase) }
if ($running) { throw 'The installed Faunix is running: close it first.' }

# /MIR deletes whatever the destination holds besides the copy: only ever mirror into an empty
# folder or a previous install.
if ((Test-Path $dest) -and (Get-ChildItem $dest -Force | Select-Object -First 1) -and -not (Test-Path $exe) -and -not (Test-Path (Join-Path $dest $marker))) {
    throw "$dest exists and is not a Faunix install: nothing done."
}

# The app was called Guettor until 13/12/2026: remove that install and its shortcut, never its data.
function Remove-OldInstall {
    $old = Join-Path $env:LOCALAPPDATA 'Programs\Guettor'
    $oldLnk = Join-Path ([Environment]::GetFolderPath('Programs')) 'Guettor.lnk'
    if ((Test-Path (Join-Path $old 'Guettor.exe')) -or (Test-Path (Join-Path $old '.guettor-install'))) {
        if (Get-Process Guettor -ErrorAction SilentlyContinue) { throw 'Guettor (the old name) is running: close it first.' }
        Remove-Item $old -Recurse -Force
        'Removed the old Guettor install.'
    }
    if (Test-Path $oldLnk) { Remove-Item $oldLnk }
}

if ($Uninstall) {
    Remove-OldInstall
    if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
    if (Test-Path $lnk) { Remove-Item $lnk }
    'Faunix uninstalled (settings kept in %LOCALAPPDATA%\Faunix).'
    return
}

if (-not (Test-Path (Join-Path $Source 'Faunix.exe'))) {
    throw "No Faunix.exe in ${Source}: run dev\publish.ps1 first."
}

Remove-OldInstall
$Source = (Resolve-Path $Source).Path.TrimEnd('\')
$a = $Source.ToLowerInvariant() + '\'
$b = $dest.ToLowerInvariant() + '\'
if ($a.StartsWith($b) -or $b.StartsWith($a)) { throw "Source and install folder overlap: $Source" }

# The marker lets a half-done install be retried or uninstalled; /XF keeps /MIR from purging it.
New-Item -ItemType Directory -Force $dest | Out-Null
Set-Content -Path (Join-Path $dest $marker) -Value 'Faunix install folder' -Encoding ascii
robocopy $Source $dest /MIR /R:2 /W:1 /XF $marker /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "robocopy failed (exit code $LASTEXITCODE)." }

$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($lnk)
$shortcut.TargetPath = $exe
$shortcut.WorkingDirectory = $dest
$shortcut.IconLocation = "$exe,0"
$e = [char]0xE9
$shortcut.Description = "Trier les vid${e}os de la cam${e}ra de chasse"
$shortcut.Save()

"Installed: $exe"
"Start menu: $lnk"
