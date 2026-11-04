# Developer tool: searches Wikimedia Commons for video files that could go into the catalogue and prints the ones that
# match the quality rules (real width/height from the API, allowed licence). Run by .github/workflows/discover.yml.
param([string[]]$Queries, [int]$MinHeight = 1080, [int]$MaxMB = 700, [int]$MinSeconds = 15)

$ua = "MacAerialScreenSaver-discover/0.4 (https://github.com/saas-codepilot/MacAerialScreenSaver)"
$allowed = '^(Public domain|CC0|CC BY( |-)|CC BY-SA|PD)'
$n = 0
foreach ($q in $Queries) {
  $n++
  if ($n -gt 40) { break }
  $url = "https://commons.wikimedia.org/w/api.php?action=query&format=json&formatversion=2&generator=search&gsrnamespace=6&gsrlimit=50" +
         "&gsrsearch=" + [uri]::EscapeDataString("$q filetype:video") +
         "&prop=imageinfo&iiprop=" + [uri]::EscapeDataString("url|size|mime|extmetadata") +
         "&iiextmetadatafilter=" + [uri]::EscapeDataString("LicenseShortName|Artist")
  $lines = @()
  try {
    $r = Invoke-RestMethod -Uri $url -UserAgent $ua -TimeoutSec 60
    $total = 0
    foreach ($p in $r.query.pages) {
      $total++
      $i = $p.imageinfo[0]
      if (-not $i) { continue }
      $lic = $i.extmetadata.LicenseShortName.value
      $mb = [math]::Round($i.size / 1MB, 1)
      $dur = [math]::Round([double]$i.duration)
      $ok = ($i.height -ge $MinHeight) -and ($lic -match $allowed) -and ($mb -le $MaxMB) -and ($dur -ge $MinSeconds)
      if ($ok) { $lines += ("{0} | {1}x{2} | {3} MB | {4}s | {5}" -f $p.title, $i.width, $i.height, $mb, $dur, $lic) }
    }
    $lines = @("query '$q': $total results, $($lines.Count) match (>=${MinHeight}p, allowed licence, <=${MaxMB} MB, >=${MinSeconds}s)") + $lines
  } catch {
    $lines = @("query '$q' FAILED: $($_.Exception.Message)")
  }
  $text = ($lines -join "`n")
  Write-Host $text
  $enc = $text -replace '%','%25' -replace "`r",'%0D' -replace "`n",'%0A'
  Write-Host "::notice title=FOUND $q::$enc"
}
