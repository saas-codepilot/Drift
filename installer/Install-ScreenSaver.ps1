<#
.SYNOPSIS
  Installs Drift as your Windows screen saver.

.DESCRIPTION
  Default (no administrator needed): copies Drift.scr to %LOCALAPPDATA%\Programs\Drift (the same folder
  the installer uses, so there is only ever one Drift.scr that Windows runs) and tells Windows (current user)
  to use it after -Minutes of inactivity. An older copy in %LOCALAPPDATA%\Drift is removed.

  With -System (run PowerShell as administrator): also copies it to C:\Windows\System32 so it appears in the list inside
  Windows' own Screen Saver Settings dialog.

  Safe to run again. Undo with Uninstall-ScreenSaver.ps1.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\Install-ScreenSaver.ps1 -Minutes 5
#>
param(
  [ValidateRange(1, 240)][int]$Minutes = 5,
  [switch]$System,
  [string]$ScrPath = (Join-Path $PSScriptRoot "Drift.scr")
)

$ErrorActionPreference = "Stop"
if (-not (Test-Path $ScrPath)) { throw "Drift.scr was not found next to this script ($ScrPath)." }

if ($System) {
  $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
  if (-not $isAdmin) { throw "-System needs PowerShell started as administrator (right-click, Run as administrator)." }
  $target = Join-Path $env:SystemRoot "System32\Drift.scr"
} else {
  $folder = Join-Path $env:LOCALAPPDATA "Programs\Drift"
  New-Item -ItemType Directory -Force -Path $folder | Out-Null
  $target = Join-Path $folder "Drift.scr"
}

if ((Resolve-Path $ScrPath).Path -ine $target) { Copy-Item -Path $ScrPath -Destination $target -Force }
$legacy = Join-Path $env:LOCALAPPDATA "Drift\Drift.scr"
if (Test-Path $legacy) { try { Remove-Item $legacy -Force } catch { Write-Host "Could not delete the old copy $legacy ($($_.Exception.Message))." } }
$key = "HKCU:\Control Panel\Desktop"
Set-ItemProperty -Path $key -Name "SCRNSAVE.EXE" -Value $target
Set-ItemProperty -Path $key -Name "ScreenSaveActive" -Value "1"
Set-ItemProperty -Path $key -Name "ScreenSaveTimeOut" -Value ([string]($Minutes * 60))
rundll32.exe user32.dll,UpdatePerUserSystemParameters

Write-Host "Installed: $target"
Write-Host "Windows will start it after $Minutes minute(s) without keyboard or mouse use."
Write-Host "Check: Settings > Personalization > Lock screen > Screen saver settings (or run: control desk.cpl,,1)."
Write-Host "If Windows does not pick it up, sign out and back in once."
