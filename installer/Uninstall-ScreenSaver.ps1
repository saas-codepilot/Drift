<#
.SYNOPSIS
  Removes Drift as the Windows screen saver (only if it is the one currently selected).
#>
$ErrorActionPreference = "Stop"
$key = "HKCU:\Control Panel\Desktop"
$current = (Get-ItemProperty -Path $key -Name "SCRNSAVE.EXE" -ErrorAction SilentlyContinue)."SCRNSAVE.EXE"
if ($current -and (Split-Path $current -Leaf) -ieq "Drift.scr") {
  Remove-ItemProperty -Path $key -Name "SCRNSAVE.EXE" -ErrorAction SilentlyContinue
  rundll32.exe user32.dll,UpdatePerUserSystemParameters
  Write-Host "Windows no longer uses Drift."
} else {
  Write-Host "Drift is not Windows' selected screen saver; nothing changed."
}
$copies = @((Join-Path $env:LOCALAPPDATA "Drift\Drift.scr"), (Join-Path $env:SystemRoot "System32\Drift.scr"))
# The copy in the installer's folder belongs to the installer when its uninstaller is there: Drift's own uninstaller removes it.
$installed = Join-Path $env:LOCALAPPDATA "Programs\Drift"
if (-not (Get-ChildItem -Path $installed -Filter "unins*.exe" -ErrorAction SilentlyContinue)) { $copies += (Join-Path $installed "Drift.scr") }
foreach ($p in $copies) {
  if (Test-Path $p) {
    try { Remove-Item $p -Force; Write-Host "Deleted $p" } catch { Write-Host "Could not delete $p ($($_.Exception.Message)). Delete it by hand if you want." }
  }
}
