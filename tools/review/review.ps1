# Developer tool. Finds freely licensed Commons videos that might suit the catalogue and renders CONTACT SHEETS
# (several real frames per clip, including the first and last seconds, where title cards and burned-in text show up)
# so a person can LOOK at the footage before it is added. Nothing here is shown to app users.
#
# Inputs : tools/review/queries.txt (search phrases) and tools/review/titles.txt (explicit "File:..." titles)
# Outputs: tools/review/out/sheet-NN.jpg and tools/review/out/index.json
param(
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
  $ok = ($i.width -ge 1900) -and ($i.height -ge 1060) -and ($lic -match $allowed) -and ($mb -le 800) -and ($dur -ge 20) -and ($title -notmatch $skipWords)
  if ($ok -and -not $found.Contains($title)) {
    $found[$title] = [ordered]@{
      title = $title; width = [int]$i.width; height = [int]$i.height; durationSeconds = $dur; sizeMB = $mb
      license = $lic; author = ((Meta $i.extmetadata 'Artist') -replace '<[^>]*>', '' -replace '\s+', ' ').Trim()
      thumbUrl = [string]$i.thumburl; pageUrl = [string]$i.descriptionurl
    }
  }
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
if (Test-Path $QueriesFile) {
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
  $label = "{0:000} | {1} | {2}x{3} | {4}s | {5} MB | {6}" -f $n, $c.title.Replace('File:', ''), $c.width, $c.height, [math]::Round($c.durationSeconds), $c.sizeMB, $c.license
  if ($label.Length -gt 190) { $label = $label.Substring(0, 190) }
  $g.DrawString($label, $font, [System.Drawing.Brushes]::White, 6, $y)
  $d = $c.durationSeconds
  $times = @(0.5, ($d * 0.25), ($d * 0.5), ($d * 0.75), ([math]::Max(1, $d - 1.5)))
  for ($f = 0; $f -lt $frameCount; $f++) {
    $x = 6 + $f * ($thumbW + 6)
    $img = Get-Image (Frame-Url $c.thumbUrl $times[$f])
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
