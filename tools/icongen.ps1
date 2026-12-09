# Renders the design's SVG icons (tools/icons/*.svg) to PNG/ICO for the app. Windows only: needs Microsoft Edge or Chrome
# (headless, used as an SVG rasteriser).
#   powershell -ExecutionPolicy Bypass -File tools/icongen.ps1
# Output in src/Reminder.App/Assets:
#   reminder.ico        16/24/32 from app-small.svg, 48/64/128/256 from app.svg (as in the design: no arcs or tilt at 32 px and below)
#   reminder-256.png    app icon for windows and dialogs
#   tray-white(.png|-update.png), tray-dark(.png|-update.png)   64 px tray icons for a dark / light taskbar
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$src = Join-Path $PSScriptRoot 'icons'
$out = Join-Path $PSScriptRoot '..\src\Reminder.App\Assets'
New-Item -ItemType Directory -Force $out | Out-Null

$browser = @(
    "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe",
    "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe",
    "$env:ProgramFiles\Google\Chrome\Application\chrome.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $browser) { throw 'Microsoft Edge or Chrome is required to render the SVG icons.' }

# Headless browsers have a minimum window size, so the icon is drawn at its exact size in the top-left corner of a larger
# transparent page and that corner is cropped out.
function Render([string]$svg, [int]$size, [string]$png) {
    $work = Join-Path $env:TEMP ('icongen-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory $work | Out-Null
    $svgUri = ([System.Uri](Resolve-Path (Join-Path $src $svg)).Path).AbsoluteUri
    $page = Join-Path $work 'page.html'
    Set-Content $page -Encoding utf8 "<!doctype html><html><body style=`"margin:0;background:transparent`"><img src=`"$svgUri`" style=`"position:absolute;left:0;top:0;width:${size}px;height:${size}px`"></body></html>"
    $big = Join-Path $work 'big.png'
    $args = @('--headless=new', '--disable-gpu', '--hide-scrollbars', '--force-device-scale-factor=1',
              '--allow-file-access-from-files', '--default-background-color=00000000', "--user-data-dir=$work\profile",
              '--window-size=800,800', "--screenshot=$big", ([System.Uri]$page).AbsoluteUri)
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue' # the browser writes harmless errors to stderr
    & $browser @args 2>&1 | Out-Null
    $ErrorActionPreference = $prev
    if (-not (Test-Path $big)) { throw "Could not render $svg" }
    $bmp = [System.Drawing.Bitmap]::FromFile($big)
    $crop = $bmp.Clone([System.Drawing.Rectangle]::new(0, 0, $size, $size), [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $crop.Save($png, [System.Drawing.Imaging.ImageFormat]::Png)
    $crop.Dispose(); $bmp.Dispose()
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}

Render 'app.svg' 256 (Join-Path $out 'reminder-256.png')
Render 'app-small.svg' 64 (Join-Path $out 'reminder-64.png') # window / taskbar icon: the small variant stays sharp at 16-32 px
foreach ($v in 'white', 'white-update', 'dark', 'dark-update') { Render "tray-$v.svg" 64 (Join-Path $out "tray-$v.png") }

# ICO with PNG-compressed images
$tmp = Join-Path $env:TEMP ('icongen-ico-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $tmp | Out-Null
$sizes = 16, 24, 32, 48, 64, 128, 256
$images = foreach ($sz in $sizes) {
    $svg = if ($sz -le 32) { 'app-small.svg' } else { 'app.svg' }
    $p = Join-Path $tmp "$sz.png"
    Render $svg $sz $p
    , [System.IO.File]::ReadAllBytes($p)
}
Remove-Item $tmp -Recurse -Force

$fs = [System.IO.File]::Create((Join-Path $out 'reminder.ico'))
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $b = if ($sz -ge 256) { 0 } else { $sz }
    $w.Write([byte]$b); $w.Write([byte]$b); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $w.Write($img) }
$w.Close(); $fs.Close()
Write-Host "Icons written to $out"
