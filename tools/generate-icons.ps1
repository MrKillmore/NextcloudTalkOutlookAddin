<#
    Erzeugt die Ribbon-Icons des Add-ins in AddIn/assets.

    Grundlage ist das offizielle Nextcloud-Talk-Symbol aus dem spreed-Projekt
    (img/app.svg, AGPL). Der Pfad ist unten fest eingetragen, das Skript braucht
    also keinen Netzzugriff.

    Gerastert wird mit Microsoft Edge im Hintergrundmodus - der Pfad nutzt
    Bogenbefehle, die sich mit System.Drawing nicht sinnvoll nachbilden lassen.

    Hinweis zur Verwendung: Das Talk-Symbol ist ein Zeichen der Nextcloud GmbH.
    Es kennzeichnet hier, womit das Add-in integriert - genau der Zweck, für den
    solche Symbole gedacht sind. Für eine Veröffentlichung im Microsoft
    Marketplace wäre das gesondert zu klären.

    Aufruf:  pwsh -File tools/generate-icons.ps1
#>

Add-Type -AssemblyName System.Drawing

$out = Join-Path $PSScriptRoot "..\AddIn\assets"
New-Item -ItemType Directory -Force $out | Out-Null

$blau = "#0082C9"                                          # Nextcloud-Blau
$grau = [Drawing.Color]::FromArgb(255, 96, 94, 92)         # Office-Grau  #605E5C
$rot  = [Drawing.Color]::FromArgb(255, 164, 38, 44)        # Office-Rot   #A4262C

# Originalpfad aus nextcloud/spreed, img/app.svg (viewBox 0 0 16 16).
$talkPfad = 'm7.9992 0.999a6.9993 6.9994 0 0 0-6.9992 6.9996 6.9993 6.9994 0 0 0 6.9992 6.9994 6.9993 6.9994 0 0 0 3.6308-1.024c0.86024 0.34184 2.7871 1.356 3.2457 0.91794 0.47922-0.45765-0.56261-2.6116-0.81238-3.412a6.9993 6.9994 0 0 0 0.935-3.4814 6.9993 6.9994 0 0 0-6.9991-6.9993zm8e-4 2.6611a4.34 4.3401 0 0 1 4.34 4.3401 4.34 4.3401 0 0 1-4.34 4.3398 4.34 4.3401 0 0 1-4.34-4.3398 4.34 4.3401 0 0 1 4.34-4.3401z'

function Find-Edge {
    @(
        "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe",
        "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe",
        "${env:ProgramFiles(x86)}\Google\Chrome\Application\chrome.exe",
        "$env:ProgramFiles\Google\Chrome\Application\chrome.exe"
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1
}

# Rastert das Talk-Symbol einmal gross; alle Groessen entstehen daraus.
function New-TalkBitmap([string] $Browser, [int] $Size) {
    $tmp = Join-Path $env:TEMP "nctalk-icons-render"
    New-Item -ItemType Directory -Force $tmp | Out-Null

    $html = "<!DOCTYPE html><html><head><style>html,body{margin:0;padding:0;background:transparent}svg{display:block}</style></head>" +
            "<body><svg width=`"$Size`" height=`"$Size`" viewBox=`"0 0 16 16`" xmlns=`"http://www.w3.org/2000/svg`">" +
            "<path d=`"$talkPfad`" fill=`"$blau`"/></svg></body></html>"

    $htmlDatei = Join-Path $tmp "talk.html"
    [System.IO.File]::WriteAllText($htmlDatei, $html, (New-Object Text.UTF8Encoding $false))

    $png = Join-Path $tmp "talk.png"
    if (Test-Path $png) { [System.IO.File]::Delete($png) }

    & $Browser --headless --disable-gpu --no-sandbox --hide-scrollbars `
               --default-background-color=00000000 --window-size=$Size,$Size `
               --screenshot=$png ([Uri] $htmlDatei).AbsoluteUri 2>&1 | Out-Null

    if (-not (Test-Path $png)) { throw "Das Talk-Symbol konnte nicht gerastert werden." }

    # Ueber einen Stream laden, damit die Datei nicht gesperrt bleibt.
    $bytes = [System.IO.File]::ReadAllBytes($png)
    $ms = New-Object IO.MemoryStream (,$bytes)
    return [Drawing.Image]::FromStream($ms)
}

function New-Canvas([int] $Size) {
    $bmp = New-Object Drawing.Bitmap $Size, $Size, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.Clear([Drawing.Color]::Transparent)
    $g.SmoothingMode      = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode  = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode    = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    return @{ Bitmap = $bmp; Graphics = $g }
}

function Save-Icon($Canvas, [string] $Path) {
    $Canvas.Graphics.Dispose()
    $Canvas.Bitmap.Save($Path, [Drawing.Imaging.ImageFormat]::Png)
    $Canvas.Bitmap.Dispose()
}

$browser = Find-Edge
if (-not $browser) { throw "Weder Edge noch Chrome gefunden - zum Rastern des SVG wird einer von beiden gebraucht." }

$talk = New-TalkBitmap $browser 512

# --- Talk-Raum hinzufügen ----------------------------------------------------
foreach ($s in 16, 32, 64, 80, 128) {
    $c = New-Canvas $s
    $c.Graphics.DrawImage($talk, (New-Object Drawing.Rectangle 0, 0, $s, $s))
    Save-Icon $c (Join-Path $out "icon-$s.png")
}

# --- Talk-Raum entfernen: Symbol mit rotem Minus-Badge -----------------------
foreach ($s in 16, 32, 80) {
    $c = New-Canvas $s

    # Etwas kleiner und nach oben links gerueckt, damit das Badge Platz hat.
    $symbolGroesse = [int] ($s * 0.78)
    $c.Graphics.DrawImage($talk, (New-Object Drawing.Rectangle 0, 0, $symbolGroesse, $symbolGroesse))

    $bd = $s * 0.52
    $bx = $s - $bd - $s * 0.02
    $by = $s - $bd - $s * 0.02

    # Weisser Ring, damit sich das Badge auch vor dem Symbol absetzt.
    $ring = New-Object Drawing.SolidBrush ([Drawing.Color]::White)
    $c.Graphics.FillEllipse($ring, [float]($bx - $s*0.05), [float]($by - $s*0.05),
                            [float]($bd + $s*0.10), [float]($bd + $s*0.10))
    $ring.Dispose()

    $badge = New-Object Drawing.SolidBrush $rot
    $c.Graphics.FillEllipse($badge, [float]$bx, [float]$by, [float]$bd, [float]$bd)
    $badge.Dispose()

    $barW = $bd * 0.54
    $barH = [Math]::Max(1.4, $bd * 0.16)
    $bar = New-Object Drawing.SolidBrush ([Drawing.Color]::White)
    $c.Graphics.FillRectangle($bar, [float]($bx + ($bd-$barW)/2), [float]($by + ($bd-$barH)/2),
                              [float]$barW, [float]$barH)
    $bar.Dispose()

    Save-Icon $c (Join-Path $out "remove-$s.png")
}

$talk.Dispose()

# --- Nextcloud-Konto: Zahnrad ------------------------------------------------
foreach ($s in 16, 32, 80) {
    $c = New-Canvas $s
    $mid = $s / 2.0
    $rTooth = $s * 0.30; $rOut = $s * 0.47; $rIn = $s * 0.13
    $teeth = 6

    $outer = New-Object Drawing.Drawing2D.GraphicsPath
    $outer.AddEllipse(($mid - $rTooth), ($mid - $rTooth), (2 * $rTooth), (2 * $rTooth))
    for ($i = 0; $i -lt $teeth; $i++) {
        $a = [Math]::PI * 2 * $i / $teeth
        $half = [Math]::PI / $teeth * 0.45

        # Bewusst vier ausgeschriebene Punkte statt einer Schleife über Wertepaare:
        # PowerShell wertet Ausdrücke wie "-$half * 0.8" in Array-Literalen nicht als
        # Zahl aus, wodurch AddPolygon ein untypisiertes Object[] bekommt und scheitert.
        $rInner = $rTooth * 0.85
        $list = New-Object 'System.Collections.Generic.List[System.Drawing.PointF]'
        $list.Add((New-Object Drawing.PointF ([float]($mid + [Math]::Cos($a - $half) * $rInner)), ([float]($mid + [Math]::Sin($a - $half) * $rInner))))
        $list.Add((New-Object Drawing.PointF ([float]($mid + [Math]::Cos($a - $half * 0.8) * $rOut)), ([float]($mid + [Math]::Sin($a - $half * 0.8) * $rOut))))
        $list.Add((New-Object Drawing.PointF ([float]($mid + [Math]::Cos($a + $half * 0.8) * $rOut)), ([float]($mid + [Math]::Sin($a + $half * 0.8) * $rOut))))
        $list.Add((New-Object Drawing.PointF ([float]($mid + [Math]::Cos($a + $half) * $rInner)), ([float]($mid + [Math]::Sin($a + $half) * $rInner))))
        $outer.AddPolygon([Drawing.PointF[]]$list.ToArray())
    }

    $inner = New-Object Drawing.Drawing2D.GraphicsPath
    $inner.AddEllipse(($mid - $rIn), ($mid - $rIn), (2 * $rIn), (2 * $rIn))

    $region = New-Object Drawing.Region $outer
    $region.Exclude($inner)
    $brush = New-Object Drawing.SolidBrush $grau
    $c.Graphics.FillRegion($brush, $region)
    $brush.Dispose(); $region.Dispose(); $outer.Dispose(); $inner.Dispose()

    Save-Icon $c (Join-Path $out "settings-$s.png")
}

Get-ChildItem $out -Filter *.png | Sort-Object Name |
    ForEach-Object { Write-Output ("  {0,-18} {1,6} Bytes" -f $_.Name, $_.Length) }
