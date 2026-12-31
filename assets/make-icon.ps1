# Menggambar ikon aplikasi (kanvas 256x256) dan menyimpannya sebagai LlamaLauncher.ico.
# -Preview FILE menyimpan semua ukuran berjajar sebagai PNG untuk diperiksa.
param([string]$Preview)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$sizes = 256, 128, 64, 48, 32, 24, 20, 16

function New-Brush([string]$Hex) { New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml($Hex)) }
function New-Rounded([single]$X, [single]$Y, [single]$W, [single]$H, [single]$R) {
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $d = 2 * $R
    $p.AddArc($X, $Y, $d, $d, 180, 90)
    $p.AddArc($X + $W - $d, $Y, $d, $d, 270, 90)
    $p.AddArc($X + $W - $d, $Y + $H - $d, $d, $d, 0, 90)
    $p.AddArc($X, $Y + $H - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    $p
}

function New-IconBitmap([int]$Size) {
    # Digambar 4x lebih besar lalu dikecilkan supaya tepinya halus.
    $big = New-Object Drawing.Bitmap ($Size * 4), ($Size * 4)
    $g = [Drawing.Graphics]::FromImage($big)
    $g.SmoothingMode = 'AntiAlias'
    $g.ScaleTransform($Size / 64, $Size / 64)
    $green = New-Brush '#0F6B50'; $cream = New-Brush '#FFF3DC'; $tan = New-Brush '#E3B47C'
    $dark = New-Brush '#12362B'; $yellow = New-Brush '#FFC53D'

    $tile = New-Rounded 4 4 248 248 56
    $g.FillPath($green, $tile)
    $g.SetClip($tile)
    # telinga
    foreach ($x in 62, 108) {
        $g.FillEllipse($cream, $x, 26, 32, 84)
        if ($Size -ge 32) { $g.FillEllipse($tan, $x + 10, 42, 12, 50) }
    }
    # leher, kepala, moncong
    $g.FillPath($cream, (New-Rounded 56 78 88 220 40))
    $g.FillPath($cream, (New-Rounded 56 74 98 82 38))
    $g.FillPath($cream, (New-Rounded 100 94 104 60 28))
    # mata dan hidung
    $eye = if ($Size -ge 32) { 18 } else { 24 }
    $g.FillEllipse($dark, 122 - $eye / 2, 108 - $eye / 2, $eye, $eye)
    if ($Size -ge 32) { $g.FillEllipse($dark, 180, 112, 10, 10) }
    # tombol play
    $g.FillPolygon($yellow, [Drawing.PointF[]]@(
        (New-Object Drawing.PointF 164, 172), (New-Object Drawing.PointF 164, 232), (New-Object Drawing.PointF 218, 202)))
    $g.Dispose()

    $out = New-Object Drawing.Bitmap $Size, $Size
    $g = [Drawing.Graphics]::FromImage($out)
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.PixelOffsetMode = 'HighQuality'
    $g.DrawImage($big, 0, 0, $Size, $Size)
    $g.Dispose(); $big.Dispose()
    $out
}

$bitmaps = $sizes | ForEach-Object { New-IconBitmap $_ }
$images = foreach ($b in $bitmaps) {
    $m = New-Object IO.MemoryStream
    $b.Save($m, [Drawing.Imaging.ImageFormat]::Png)
    , $m.ToArray()
}
$file = [IO.File]::Create("$PSScriptRoot\LlamaLauncher.ico")
$w = New-Object IO.BinaryWriter $file
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = [byte]($sizes[$i] % 256)   # 0 berarti 256
    $w.Write($s); $w.Write($s); $w.Write([uint16]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($data in $images) { $w.Write([byte[]]$data) }
$w.Dispose()

if ($Preview) {
    $sheet = New-Object Drawing.Bitmap 700, 280
    $g = [Drawing.Graphics]::FromImage($sheet)
    $g.Clear([Drawing.Color]::White)
    $x = 10
    foreach ($b in $bitmaps) { $g.DrawImage($b, $x, 12, $b.Width, $b.Height); $x += $b.Width + 12 }
    $g.Dispose()
    $sheet.Save($Preview)
}
