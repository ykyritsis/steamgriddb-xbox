# Draws the Game Bar icon: four tiles, one filled. Plain white (dark theme) and near-black (light theme), like Game Bar's own.
Add-Type -AssemblyName System.Drawing
$icons = "$(Split-Path $PSScriptRoot)\SteamGridDB.Xbox\Assets\Icons"
function New-Tile([double]$x, [double]$y, [double]$w, [double]$r) {
  $p = New-Object Drawing.Drawing2D.GraphicsPath
  $p.AddArc($x, $y, $r, $r, 180, 90); $p.AddArc($x + $w - $r, $y, $r, $r, 270, 90)
  $p.AddArc($x + $w - $r, $y + $w - $r, $r, $r, 0, 90); $p.AddArc($x, $y + $w - $r, $r, $r, 90, 90); $p.CloseFigure(); $p
}
function New-Icon([string]$path, [int]$n, [Drawing.Color]$color) {
  $bmp = New-Object Drawing.Bitmap $n, $n
  $g = [Drawing.Graphics]::FromImage($bmp); $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
  $t = [Math]::Max(1.3, $n * 0.075); $pen = New-Object Drawing.Pen $color, ([single]$t)
  $a = $n * 0.08; $w = $n * 0.38; $b = $n - $a - $w; $r = $n * 0.15
  $g.FillPath((New-Object Drawing.SolidBrush $color), (New-Tile $a $a $w $r))
  foreach ($c in @($b, $a), @($a, $b), @($b, $b)) { $g.DrawPath($pen, (New-Tile ($c[0] + $t / 2) ($c[1] + $t / 2) ($w - $t) ($r * 0.8))) }
  $g.Dispose(); $bmp.Save($path, [Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
}
foreach ($n in 16, 20, 24, 32, 44, 256) {
  New-Icon "$icons\icon.targetsize-$n.png" $n ([Drawing.Color]::White)
  New-Icon "$icons\icon.light.targetsize-$n.png" $n ([Drawing.Color]::FromArgb(27, 27, 27))
}
