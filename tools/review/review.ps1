# Developer tool. Finds freely licensed Commons videos that might suit the catalogue and renders CONTACT SHEETS
# (several real frames per clip, including the first and last seconds, where title cards and burned-in text show up)
# so a person can LOOK at the footage before it is added. Nothing here is shown to app users.
#
# Inputs : tools/review/queries.txt (search phrases) and tools/review/titles.txt (explicit "File:..." titles)
# Outputs: tools/review/out/sheet-NN.jpg and tools/review/out/index.json
param(
  [string]$Mode = "",   # "discover" (default) or "catalog": review exactly the items of catalog.json, with their trims
  [string]$QueriesFile = "tools/review/queries.txt",
  [string]$TitlesFile = "tools/review/titles.txt",
  [string]$OutDir = "tools/review/out",
  [int]$MaxCandidates = 150,
  [int]$RowsPerSheet = 7
)
$ErrorActionPreference = "Stop"
trap { $m = ($_ | Out-String) + ($_.ScriptStackTrace); Write-Host "::error title=REVIEW FAILED::$($m -replace "`r?`n",' | ')"; exit 1 }
Add-Type -AssemblyName System.Drawing
$ua = "MacAerialScreenSaver-review/0.6 (https://github.com/saas-codepilot/MacAerialScreenSaver)"
$allowed = '^(Public domain|CC0|CC BY( |-)|CC BY-SA|PD)'
$skipWords = 'interview|lecture|talk|presentation|screencast|tutorial|logo|simulation|animation|tutorial|lesson|news|press conference|webinar|trailer|reel'
$thumbW = 330   # a standard Wikimedia thumbnail width
if ($Mode -eq "" -and (Test-Path "tools/review/mode.txt")) { $Mode = (Get-Content "tools/review/mode.txt" -Encoding UTF8 | Select-Object -First 1).Trim() }
if ($Mode -eq "") { $Mode = "discover" }
Write-Host "review mode: $Mode"
if (Test-Path $OutDir) { Get-ChildItem $OutDir -File | Remove-Item -Force } else { New-Item -ItemType Directory -Path $OutDir | Out-Null }

function Norm([string]$t) {
  $t = $t.Trim().Replace('_', ' ')
  if ($t -notlike 'File:*') { $t = "File:$t" }
  $n = $t.Substring(5).Trim()
  if ($n.Length -gt 0) { $n = $n.Substring(0,1).ToUpperInvariant() + $n.Substring(1) }
  return "File:$n"
}
function Meta($meta, [string]$name) { if ($meta -and $meta.$name) { return [string]$meta.$name.value } else { return "" } }
function Api([string]$query) {
  $url = "https://commons.wikimedia.org/w/api.php?action=query&format=json&formatversion=2&prop=imageinfo" +
         "&iiprop=" + [uri]::EscapeDataString("url|size|mime|sha1|extmetadata") + "&iiurlwidth=$thumbW" +
         "&iiextmetadatafilter=" + [uri]::EscapeDataString("LicenseShortName|Artist") + $query
  for ($a = 0; $a -lt 3; $a++) {
    try { return Invoke-RestMethod -Uri $url -UserAgent $ua -TimeoutSec 60 } catch { Start-Sleep 3 }
  }
  return $null
}

$found = [ordered]@{}
function Consider($p) {
  if (-not $p.imageinfo) { return }
  $i = $p.imageinfo[0]
  $title = [string]$p.title
  $lic = Meta $i.extmetadata 'LicenseShortName'
  $mb = [math]::Round($i.size / 1MB, 1)
  $dur = [double]$i.duration
  $ok = $script:forceAll -or (($i.width -ge 1900) -and ($i.height -ge 1060) -and ($lic -match $allowed) -and ($mb -le 800) -and ($dur -ge 20) -and ($title -notmatch $skipWords))
  if ($ok -and -not $found.Contains($title)) {
    $found[$title] = [ordered]@{
      title = $title; width = [int]$i.width; height = [int]$i.height; durationSeconds = $dur; sizeMB = $mb
      license = $lic; author = ((Meta $i.extmetadata 'Artist') -replace '<[^>]*>', '' -replace '\s+', ' ').Trim()
      thumbUrl = [string]$i.thumburl; pageUrl = [string]$i.descriptionurl; fileUrl = ([string]$i.url).Split('?')[0]
    }
  }
}

$trims = @{}
if ($Mode -eq "catalog") {
  $cat = Get-Content "src/MacAerialScreenSaver/Library/catalog.json" -Raw -Encoding UTF8 | ConvertFrom-Json
  $titlesFromCatalog = @()
  foreach ($it in @($cat.items | Where-Object { $_.sourceId -eq 'commons' })) {
    $nt = Norm $it.sourceKey
    $titlesFromCatalog += $nt
    $trims[$nt.ToLowerInvariant()] = @{ start = [double]($it.startTrimSeconds); end = [double]($it.endTrimSeconds); id = [string]$it.id }
  }
  $script:forceAll = $true
  Set-Content -Path "tools/review/.catalog-titles.txt" -Value $titlesFromCatalog -Encoding UTF8
  $TitlesFile = "tools/review/.catalog-titles.txt"
  $QueriesFile = ""
}
if (Test-Path $TitlesFile) {
  $titles = @(Get-Content $TitlesFile -Encoding UTF8 | Where-Object { $_.Trim() -ne "" -and -not $_.StartsWith('#') } | ForEach-Object { Norm $_ })
  for ($k = 0; $k -lt $titles.Count; $k += 10) {
    $chunk = $titles[$k..([Math]::Min($k + 9, $titles.Count - 1))]
    $r = Api ("&titles=" + [uri]::EscapeDataString(($chunk -join '|')))
    if ($r -and $r.query) { foreach ($p in $r.query.pages) { Consider $p } }
  }
}
Write-Host "after explicit titles: $($found.Count)"
if ($QueriesFile -ne "" -and (Test-Path $QueriesFile)) {
  foreach ($q in (Get-Content $QueriesFile -Encoding UTF8 | Where-Object { $_.Trim() -ne "" -and -not $_.StartsWith('#') })) {
    $before = $found.Count
    $r = Api ("&generator=search&gsrnamespace=6&gsrlimit=50&gsrsearch=" + [uri]::EscapeDataString("$q filetype:video"))
    if ($r -and $r.query) { foreach ($p in $r.query.pages) { Consider $p } }
    Write-Host "query '$q': +$($found.Count - $before)"
  }
}

$cands = @($found.Values | Select-Object -First $MaxCandidates)
Write-Host "candidates to render: $($cands.Count)"

function Frame-Url([string]$thumb, [double]$t) {
  $s = [string]([math]::Round($t, 1)).ToString([Globalization.CultureInfo]::InvariantCulture)
  if ($thumb -match '/(\d+)px--') { return ($thumb -replace '/(\d+)px--', "/`$1px-seek%3D$s-") }
  return ($thumb -replace '/(\d+)px-', "/`$1px-seek%3D$s-")
}
function Get-Image([string]$url) {
  for ($a = 0; $a -lt 3; $a++) {
    try {
      $r = Invoke-WebRequest -Uri $url -UserAgent $ua -TimeoutSec 90 -UseBasicParsing
      $ms = New-Object System.IO.MemoryStream (, [byte[]]$r.Content)
      return [System.Drawing.Image]::FromStream($ms)
    } catch { $script:lastErr = $_.Exception.Message; Start-Sleep 4 }
  }
  return $null
}

# Real frames: ffmpeg seeks inside the ORIGINAL file over HTTP (only the needed bytes are fetched), so every picture on a
# sheet comes from the file that would be downloaded. If ffmpeg is missing, the Commons thumbnail service is used instead.
$ffmpeg = (Get-Command ffmpeg -ErrorAction SilentlyContinue)
Write-Host "ffmpeg available: $([bool]$ffmpeg)"
$tmpDir = Join-Path ([System.IO.Path]::GetTempPath()) "mas-review-frames"
New-Item -ItemType Directory -Force -Path $tmpDir | Out-Null
function Get-FrameFromFile([string]$fileUrl, [double]$t) {
  if (-not $ffmpeg) { return $null }
  $out = Join-Path $tmpDir ("f{0}.jpg" -f ([guid]::NewGuid().ToString('N')))
  $tt = $t.ToString([Globalization.CultureInfo]::InvariantCulture)
  for ($a = 0; $a -lt 2; $a++) {
    try {
      & ffmpeg -v error -y -user_agent $ua -ss $tt -i $fileUrl -frames:v 1 -vf "scale=330:-2" -q:v 4 $out 2>$null
      if ((Test-Path $out) -and (Get-Item $out).Length -gt 500) {
        $bytes = [System.IO.File]::ReadAllBytes($out); Remove-Item $out -Force
        $ms = New-Object System.IO.MemoryStream (, $bytes)
        return [System.Drawing.Image]::FromStream($ms)
      }
    } catch { $script:lastErr = $_.Exception.Message }
  }
  return $null
}
$frameCount = 5
$cellH = [int]($thumbW * 9 / 16)
$labelH = 34
$sheetW = $thumbW * $frameCount + 6 * ($frameCount + 1)
$rowH = $cellH + $labelH + 6
$font = New-Object System.Drawing.Font("Segoe UI", 12)
$sheetNo = 0; $rowIdx = 0; $bmp = $null; $g = $null
$index = @(); $frameFail = 0; $frameOk = 0; $firstErr = ""
function Start-Sheet {
  $script:bmp = New-Object System.Drawing.Bitmap($sheetW, ($rowH * $RowsPerSheet + 6))
  $script:g = [System.Drawing.Graphics]::FromImage($script:bmp)
  $script:g.Clear([System.Drawing.Color]::FromArgb(20, 20, 20))
  $script:rowIdx = 0
}
function Save-Sheet {
  if ($null -eq $script:bmp) { return }
  $script:sheetNo++
  $path = Join-Path $OutDir ("sheet-{0:00}.jpg" -f $script:sheetNo)
  $enc = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object { $_.MimeType -eq 'image/jpeg' }
  $ep = New-Object System.Drawing.Imaging.EncoderParameters(1)
  $ep.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter([System.Drawing.Imaging.Encoder]::Quality, [long]78)
  $script:bmp.Save((Join-Path $PWD $path), $enc, $ep)
  $script:g.Dispose(); $script:bmp.Dispose(); $script:bmp = $null
}

$n = 0
foreach ($c in $cands) {
  $n++
  if ($null -eq $bmp) { Start-Sheet }
  $y = 6 + $rowIdx * $rowH
  $trTxt = ""; $trr = $trims[$c.title.ToLowerInvariant()]; if ($trr) { $trTxt = " | trim {0}/{1}s" -f $trr.start, $trr.end }
  $label = "{0:000} | {1} | {2}x{3} | {4}s | {5} MB | {6}{7}" -f $n, $c.title.Replace('File:', ''), $c.width, $c.height, [math]::Round($c.durationSeconds), $c.sizeMB, $c.license, $trTxt
  if ($label.Length -gt 190) { $label = $label.Substring(0, 190) }
  $g.DrawString($label, $font, [System.Drawing.Brushes]::White, 6, $y)
  $d = $c.durationSeconds
  $tr = $trims[$c.title.ToLowerInvariant()]
  $ts = if ($tr) { $tr.start } else { 0 }; $te = if ($tr) { $tr.end } else { 0 }
  $lastT = [math]::Max(1, $d - $te - 0.3)   # the last picture a viewer would see after the trim
  $span = [math]::Max(1, $lastT - $ts)
  $times = @(($ts + 0.5), ($ts + $span * 0.25), ($ts + $span * 0.5), ($ts + $span * 0.75), $lastT)
  for ($f = 0; $f -lt $frameCount; $f++) {
    $x = 6 + $f * ($thumbW + 6)
    $img = Get-FrameFromFile $c.fileUrl $times[$f]
    if (-not $img) { $img = Get-Image (Frame-Url $c.thumbUrl $times[$f]) }
    if ($img) {
      $g.DrawImage($img, $x, ($y + $labelH), $thumbW, $cellH); $img.Dispose(); $frameOk++
    } else {
      $frameFail++; if ($firstErr -eq "") { $firstErr = "$($c.title) frame $f : $script:lastErr" }
      $g.FillRectangle([System.Drawing.Brushes]::DimGray, $x, ($y + $labelH), $thumbW, $cellH)
      $g.DrawString("no frame", $font, [System.Drawing.Brushes]::White, $x + 6, $y + $labelH + 6)
    }
  }
  $c['n'] = $n; $c['sheet'] = $sheetNo + 1
  $index += $c
  $rowIdx++
  if ($rowIdx -ge $RowsPerSheet) { Save-Sheet }
}
Save-Sheet
$index | ConvertTo-Json -Depth 5 | Out-File (Join-Path $OutDir "index.json") -Encoding utf8
$msg = "review: $($cands.Count) candidates on $sheetNo sheets; frames ok $frameOk, failed $frameFail. $firstErr"
Write-Host $msg
Write-Host "::notice title=REVIEW::$msg"

exit 0
