# Asks the real Wikimedia Commons API about every catalogue item and writes src/MacAerialScreenSaver/Library/catalog.resolved.json:
# the real file URL, size, width/height, duration, SHA-1, licence and author as reported by the source on the day it ran.
# The app embeds this file so it can still download straight from upload.wikimedia.org when commons.wikimedia.org
# (the API host) is unreachable on someone's network. Downloads are still checked against the size and SHA-1 in it.
$ErrorActionPreference = "Stop"
trap { $m = ($_ | Out-String) + ($_.ScriptStackTrace); Write-Host "::error title=SNAPSHOT FAILED::$($m -replace "`r?`n",' | ')"; exit 1 }
$ua = "MacAerialScreenSaver-snapshot/0.5 (https://github.com/saas-codepilot/MacAerialScreenSaver)"
$catalogPath = "src/MacAerialScreenSaver/Library/catalog.json"
$outPath = "src/MacAerialScreenSaver/Library/catalog.resolved.json"
$allowed = '^(Public domain|CC0|CC BY( |-)|CC BY-SA|PD)'

function Norm([string]$t) {
  $t = $t.Trim().Replace('_', ' ')
  if ($t -notlike 'File:*') { $t = "File:$t" }
  $n = $t.Substring(5).Trim()
  if ($n.Length -gt 0) { $n = $n.Substring(0,1).ToUpperInvariant() + $n.Substring(1) }
  return "File:$n"
}
function Meta($meta, [string]$name) { if ($meta -and $meta.$name) { return [string]$meta.$name.value } else { return "" } }

$catalog = Get-Content $catalogPath -Raw -Encoding UTF8 | ConvertFrom-Json
$items = @($catalog.items | Where-Object { $_.sourceId -eq 'commons' })
$result = [ordered]@{}
$missing = @()
for ($i = 0; $i -lt $items.Count; $i += 10) {
  $chunk = $items[$i..([Math]::Min($i + 9, $items.Count - 1))]
  $titles = ($chunk | ForEach-Object { Norm $_.sourceKey }) -join '|'
  $url = "https://commons.wikimedia.org/w/api.php?action=query&format=json&formatversion=2&prop=imageinfo" +
         "&iiprop=" + [uri]::EscapeDataString("url|size|mime|sha1|extmetadata") +
         "&iiextmetadatafilter=" + [uri]::EscapeDataString("LicenseShortName|LicenseUrl|Artist") +
         "&titles=" + [uri]::EscapeDataString($titles)
  $r = Invoke-RestMethod -Uri $url -UserAgent $ua -TimeoutSec 60
  $byTitle = @{}
  foreach ($p in $r.query.pages) { if ($p.imageinfo) { $byTitle[(Norm $p.title).ToLowerInvariant()] = $p } }
  foreach ($it in $chunk) {
    $p = $byTitle[(Norm $it.sourceKey).ToLowerInvariant()]
    if (-not $p) { $missing += $it.id; continue }
    $info = $p.imageinfo[0]
    $lic = Meta $info.extmetadata 'LicenseShortName'
    if ($lic -notmatch $allowed) { $missing += "$($it.id) (licence '$lic' not allowed)"; continue }
    $rawArtist = (Meta $info.extmetadata 'Artist') -replace '<[^>]*>', ''
    $artist = [System.Net.WebUtility]::HtmlDecode($rawArtist)
    $artist = ($artist -replace '\s+', ' ').Trim()
    $result[$it.id] = [ordered]@{
      downloadUrl = ([string]$info.url).Split('?')[0]
      sizeBytes = [long]$info.size
      width = [int]$info.width
      height = [int]$info.height
      durationSeconds = [double]$info.duration
      licenseName = $lic
      licenseUrl = (Meta $info.extmetadata 'LicenseUrl')
      author = $artist
      pageUrl = [string]$info.descriptionurl
      sha1 = [string]$info.sha1
      mime = [string]$info.mime
    }
  }
}
$doc = [ordered]@{ generatedUtc = (Get-Date).ToUniversalTime().ToString("yyyy-MM-dd"); items = $result }
$json = $doc | ConvertTo-Json -Depth 6
[System.IO.File]::WriteAllText((Join-Path $PWD $outPath), $json, (New-Object System.Text.UTF8Encoding $false))
$msg = "snapshot: $($result.Count) of $($items.Count) items resolved. Not resolved or not allowed: $($missing -join '; ')"
Write-Host $msg
Write-Host "::notice title=SNAPSHOT::$msg"
if ($result.Count -lt ($items.Count - 3)) { throw "too many catalogue items did not resolve" }
