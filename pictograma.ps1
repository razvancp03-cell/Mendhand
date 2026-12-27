# Genereaza src\app.ico
Add-Type -AssemblyName System.Drawing
$sizes = 16, 20, 24, 32, 48, 64, 128, 256
$images = foreach ($n in $sizes) {
  $bmp = New-Object Drawing.Bitmap $n, $n
  $g = [Drawing.Graphics]::FromImage($bmp); $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
  $r = [single]($n * 0.44); $e = [single]($n - $r)
  $p = New-Object Drawing.Drawing2D.GraphicsPath
  $p.AddArc(0, 0, $r, $r, 180, 90); $p.AddArc($e, 0, $r, $r, 270, 90); $p.AddArc($e, $e, $r, $r, 0, 90); $p.AddArc(0, $e, $r, $r, 90, 90); $p.CloseFigure()
  $bg = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(76, 194, 165)); $g.FillPath($bg, $p)
  $pen = New-Object Drawing.Pen ([Drawing.Color]::FromArgb(14, 26, 23)), ([single]($n * 0.105)); $pen.LineJoin = 'Round'; $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
  $pts = @(@(0.14, 0.60), @(0.27, 0.60), @(0.37, 0.27), @(0.50, 0.70), @(0.63, 0.27), @(0.73, 0.60), @(0.86, 0.60)) | ForEach-Object { New-Object Drawing.PointF ([single]($_[0] * $n)), ([single]($_[1] * $n)) }
  $g.DrawLines($pen, [Drawing.PointF[]]$pts)
  $ms = New-Object IO.MemoryStream; $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $bmp.Dispose()
  , $ms.ToArray()
}
$out = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
  $b = [byte]($sizes[$i] % 256)
  $w.Write($b); $w.Write($b); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
  $offset += $images[$i].Length
}
foreach ($d in $images) { $w.Write([byte[]]$d) }
[IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'src\app.ico'), $out.ToArray())
[IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'pictograma.png'), $images[-1])