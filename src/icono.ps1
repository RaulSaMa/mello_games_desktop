# Genera src\aurora.ico (icono «Noche boreal») con System.Drawing: no hace falta ningún programa extra.
# Solo hay que ejecutarlo si se cambia el diseño del icono:  powershell -File src\icono.ps1
Add-Type -AssemblyName System.Drawing
$out = Join-Path $PSScriptRoot "aurora.ico"
$sizes = 16, 20, 24, 32, 40, 48, 64, 256

function New-RoundRect([float]$r) {
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc(0, 0, $d, $d, 180, 90); $p.AddArc(256 - $d, 0, $d, $d, 270, 90)
    $p.AddArc(256 - $d, 256 - $d, $d, $d, 0, 90); $p.AddArc(0, 256 - $d, $d, $d, 90, 90)
    $p.CloseFigure(); $p
}
function Draw-Ribbon($g, [float]$width, [int]$alpha, [float[]]$pts) {
    $br = New-Object Drawing.Drawing2D.LinearGradientBrush ([Drawing.PointF]::new(-2, 0)), ([Drawing.PointF]::new(258, 0)),   # cubre las puntas redondeadas (si no, el degradado se repite)
        ([Drawing.Color]::FromArgb($alpha, 0x38, 0xBD, 0xF8)), ([Drawing.Color]::FromArgb($alpha, 0xA7, 0x8B, 0xFA))
    $pen = New-Object Drawing.Pen $br, $width
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $g.DrawBezier($pen, $pts[0], $pts[1], $pts[2], $pts[3], $pts[4], $pts[5], $pts[6], $pts[7])
    $pen.Dispose(); $br.Dispose()
}
function Draw-Star($g, [float]$x, [float]$y, [float]$r, [int]$alpha) {
    $b = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb($alpha, 255, 255, 255))
    $g.FillEllipse($b, $x - $r, $y - $r, 2 * $r, 2 * $r); $b.Dispose()
}

$pngs = foreach ($s in $sizes) {
    $bmp = New-Object Drawing.Bitmap $s, $s
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    $g.ScaleTransform($s / 256, $s / 256)
    $bg = New-Object Drawing.Drawing2D.LinearGradientBrush ([Drawing.PointF]::new(0, 0)), ([Drawing.PointF]::new(0, 256)),
        ([Drawing.Color]::FromArgb(0x0B, 0x10, 0x30)), ([Drawing.Color]::FromArgb(0x2A, 0x17, 0x60))
    $g.FillPath($bg, (New-RoundRect 56))
    # Cuanto más pequeño, más simple y grueso, para que se siga reconociendo en la barra de tareas
    if ($s -ge 48) {
        Draw-Ribbon $g 34 255 @(34, 178, 78, 96, 128, 160, 222, 76)
        Draw-Ribbon $g 16 140 @(34, 218, 88, 160, 142, 206, 222, 140)
        Draw-Star $g 70 62 7 255; Draw-Star $g 118 40 4 205; Draw-Star $g 190 186 4 180
    } elseif ($s -ge 24) {
        Draw-Ribbon $g 40 255 @(34, 178, 78, 96, 128, 160, 222, 76)
        Draw-Star $g 70 62 12 255
    } else {
        Draw-Ribbon $g 48 255 @(34, 178, 78, 96, 128, 160, 222, 76)
    }
    $ms = New-Object IO.MemoryStream
    $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    , $ms.ToArray()
}

# Formato .ico: cabecera, una entrada por tamaño y las imágenes PNG seguidas
$f = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $f
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $pngs[$i].Length
    $w.Write([byte]($s % 256)); $w.Write([byte]($s % 256)); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$len); $w.Write([uint32]$offset)
    $offset += $len
}
foreach ($p in $pngs) { $w.Write($p) }
[IO.File]::WriteAllBytes($out, $f.ToArray())
"Creado $out"
