<#
.SYNOPSIS
  Removes MacAerialScreenSaver as the Windows screen saver (only if it is the one currently selected).
#>
$ErrorActionPreference = "Stop"
$key = "HKCU:\Control Panel\Desktop"
$current = (Get-ItemProperty -Path $key -Name "SCRNSAVE.EXE" -ErrorAction SilentlyContinue)."SCRNSAVE.EXE"
if ($current -and (Split-Path $current -Leaf) -ieq "MacAerialScreenSaver.scr") {
  Remove-ItemProperty -Path $key -Name "SCRNSAVE.EXE" -ErrorAction SilentlyContinue
  rundll32.exe user32.dll,UpdatePerUserSystemParameters
  Write-Host "Windows no longer uses MacAerialScreenSaver."
} else {
  Write-Host "MacAerialScreenSaver is not Windows' selected screen saver; nothing changed."
}
foreach ($p in @((Join-Path $env:LOCALAPPDATA "MacAerialScreenSaver\MacAerialScreenSaver.scr"), (Join-Path $env:SystemRoot "System32\MacAerialScreenSaver.scr"))) {
  if (Test-Path $p) {
    try { Remove-Item $p -Force; Write-Host "Deleted $p" } catch { Write-Host "Could not delete $p ($($_.Exception.Message)). Delete it by hand if you want." }
  }
}
