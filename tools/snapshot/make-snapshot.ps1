# Asks the real Wikimedia Commons API about every catalogue item and writes src/MacAerialScreenSaver/Library/catalog.resolved.json:
# the real file URL, size, width/height, duration, SHA-1, licence and author as reported by the source on the day it ran.
# It also records, for every item, the small streamable preview Commons itself offers (transcodes) and writes a REAL thumbnail
# (a frame cut by ffmpeg from the actual video file) to src/MacAerialScreenSaver/Library/thumbs/<id>.jpg, which the app embeds.
# The app embeds this file so it can still download straight from upload.wikimedia.org when commons.wikimedia.org
# (the API host) is unreachable on someone's network. Downloads are still checked against the size and SHA-1 in it.
$ErrorActionPreference = "Stop"
trap { $m = ($_ | Out-String) + ($_.ScriptStackTrace); Write-Host "::error title=SNAPSHOT FAILED::$($m -replace "`r?`n",' | ')"; exit 1 }
$ua = "MacAerialScreenSaver-snapshot/0.5 (https://github.com/saas-codepilot/MacAerialScreenSaver)"
$catalogPath = "src/MacAerialScreenSaver/Library/catalog.json"
$thumbDir = "src/MacAerialScreenSaver/Library/thumbs"
Add-Type -AssemblyName System.Drawing
$ffmpeg = Get-Command ffmpeg -ErrorAction SilentlyContinue
Write-Host "ffmpeg available: $([bool]$ffmpeg)"
New-Item -ItemType Directory -Force -Path $thumbDir | Out-Null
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

# Average brightness of a picture (0..255) from a 16x9 downscale, to reject black or blown-out frames as thumbnails.
function Brightness([string]$file) {
  $img = [System.Drawing.Bitmap]::FromFile((Resolve-Path $file))
  try {
    $small = New-Object System.Drawing.Bitmap($img, 16, 9)
    $sum = 0.0
    for ($x = 0; $x -lt 16; $x++) { for ($y = 0; $y -lt 9; $y++) { $c = $small.GetPixel($x, $y); $sum += (0.299 * $c.R + 0.587 * $c.G + 0.114 * $c.B) } }
    $small.Dispose()
    return $sum / 144
  } finally { $img.Dispose() }
}
# Cuts one frame out of the real file (HTTP range seek: only the needed bytes are fetched). Returns the second used, or -1.
function Make-Thumb([string]$url, [string]$id, [double]$dur, [double]$ts, [double]$te) {
  if (-not $ffmpeg) { return -1 }
  $span = [math]::Max(2, $dur - $ts - $te)
  $out = Join-Path $thumbDir "$id.jpg"
  foreach ($f in 0.3, 0.5, 0.15, 0.7) {
    $t = [math]::Round($ts + $span * $f, 1)
    $tt = $t.ToString([Globalization.CultureInfo]::InvariantCulture)
    if (Test-Path $out) { Remove-Item $out -Force }
    $err = ""
    foreach ($try in 1..4) {
      $err = (& ffmpeg -v error -y -user_agent $ua -ss $tt -i $url -frames:v 1 -vf "scale=640:-2" -q:v 3 $out 2>&1 | Out-String)
      if ($err -notmatch '429') { break }
      Write-Host "429 from the video server, waiting before retry $try"
      Start-Sleep -Seconds (20 * $try)
    }
    Start-Sleep -Milliseconds 1500
    if ((Test-Path $out) -and (Get-Item $out).Length -gt 2000) {
      try { $b = [double](Brightness $out) } catch { $script:thumbErr = "brightness: $($_.Exception.Message)"; return $t }
      if ($b -ge 14 -and $b -le 244) { return $t }
      $script:thumbErr = "frame at $tt s too dark/bright ($b)"
    } else { $script:thumbErr = "ffmpeg: $($err.Trim()) exit=$LASTEXITCODE" }
  }
  return -1
}
# The smallest streamable WebM transcode Commons made (360p preferred), checked with a HEAD request so a dead link is never listed.
function Find-Preview($derivatives) {
  $cands = @($derivatives | Where-Object { $_.src -like 'https://upload.wikimedia.org/*' -and $_.type -match 'webm' -and $_.height -ge 240 -and $_.height -le 720 } | Sort-Object { [math]::Abs([int]$_.height - 360) })
  foreach ($d in $cands) {
    Start-Sleep -Milliseconds 800
    try {
      $r = Invoke-WebRequest -Uri $d.src -Method Head -UserAgent $ua -TimeoutSec 30 -UseBasicParsing
      $len = [long]($r.Headers['Content-Length'] | Select-Object -First 1)
      if ($r.StatusCode -eq 200 -and $len -gt 10000) { return @{ url = [string]$d.src; width = [int]$d.width; height = [int]$d.height; size = $len } }
    } catch { }
  }
  return $null
}

$catalog = Get-Content $catalogPath -Raw -Encoding UTF8 | ConvertFrom-Json
$items = @($catalog.items | Where-Object { $_.sourceId -eq 'commons' })
$result = [ordered]@{}
$script:thumbErr = ""; $missing = @(); $noThumb = @(); $noPreview = @()
for ($i = 0; $i -lt $items.Count; $i += 10) {
  $chunk = $items[$i..([Math]::Min($i + 9, $items.Count - 1))]
  $titles = ($chunk | ForEach-Object { Norm $_.sourceKey }) -join '|'
  $url = "https://commons.wikimedia.org/w/api.php?action=query&format=json&formatversion=2&prop=imageinfo" +
         "&iiprop=" + [uri]::EscapeDataString("url|size|mime|sha1|extmetadata") +
         "&iiextmetadatafilter=" + [uri]::EscapeDataString("LicenseShortName|LicenseUrl|Artist") +
         "&titles=" + [uri]::EscapeDataString($titles)
  $r = Invoke-RestMethod -Uri $url -UserAgent $ua -TimeoutSec 60
  $vurl = "https://commons.wikimedia.org/w/api.php?action=query&format=json&formatversion=2&prop=videoinfo&viprop=derivatives&titles=" + [uri]::EscapeDataString($titles)
  $derivByTitle = @{}
  try {
    $vr = Invoke-RestMethod -Uri $vurl -UserAgent $ua -TimeoutSec 60
    foreach ($p in $vr.query.pages) { if ($p.videoinfo) { $derivByTitle[(Norm $p.title).ToLowerInvariant()] = $p.videoinfo[0].derivatives } }
  } catch { Write-Host "videoinfo query failed: $($_.Exception.Message)" }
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
    $dlUrl = ([string]$info.url).Split('?')[0]
    $ts = [double]$it.startTrimSeconds; $te = [double]$it.endTrimSeconds
    $thumbAt = Make-Thumb $dlUrl $it.id ([double]$info.duration) $ts $te
    if ($thumbAt -lt 0) { $noThumb += $it.id; if ($noThumb.Count -le 2) { Write-Host "::notice title=THUMB $($it.id)::$($script:thumbErr -replace "`r?`n",' | ')" } }
    $prev = Find-Preview $derivByTitle[(Norm $it.sourceKey).ToLowerInvariant()]
    if (-not $prev) { $noPreview += $it.id }
    $result[$it.id] = [ordered]@{
      downloadUrl = $dlUrl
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
      previewUrl = $(if ($prev) { $prev.url } else { "" })
      previewWidth = $(if ($prev) { $prev.width } else { 0 })
      previewHeight = $(if ($prev) { $prev.height } else { 0 })
      previewSizeBytes = $(if ($prev) { $prev.size } else { 0 })
      thumbSeconds = $(if ($thumbAt -ge 0) { [int][math]::Round($thumbAt) } else { 0 })
    }
  }
}
$doc = [ordered]@{ generatedUtc = (Get-Date).ToUniversalTime().ToString("yyyy-MM-dd"); items = $result }
$json = $doc | ConvertTo-Json -Depth 6
[System.IO.File]::WriteAllText((Join-Path $PWD $outPath), $json, (New-Object System.Text.UTF8Encoding $false))
$msg = "snapshot: $($result.Count) of $($items.Count) items resolved. Not resolved or not allowed: $($missing -join '; '). Without thumbnail: $($noThumb -join ', '). Without preview stream: $($noPreview -join ', ')"
# thumbnails of items that left the catalogue are removed
Get-ChildItem $thumbDir -Filter *.jpg | Where-Object { -not $result.Contains($_.BaseName) } | Remove-Item -Force
Write-Host $msg
Write-Host "::notice title=SNAPSHOT::$msg"
if ($result.Count -lt ($items.Count - 3)) { throw "too many catalogue items did not resolve" }
