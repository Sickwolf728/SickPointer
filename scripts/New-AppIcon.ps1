$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
# Draw the two opposing pointer marks of the control panel at each native icon size.
$variants = @(16, 24, 32, 48, 64, 128, 256)
$frames = foreach ($px in $variants) {
    $bmp = [Drawing.Bitmap]::new($px, $px)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.ScaleTransform($px / 64.0, $px / 64.0)
    $path = [Drawing.Drawing2D.GraphicsPath]::new()
    $path.AddArc(1,1,24,24,180,90)
    $path.AddArc(39,1,24,24,270,90)
    $path.AddArc(39,39,24,24,0,90)
    $path.AddArc(1,39,24,24,90,90)
    $path.CloseFigure()
    $dark=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#13212E'))
    $green=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#54E2C2'))
    $orange=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#FF9A79'))
    $g.FillPath($dark,$path)
    $g.FillPolygon($green,[Drawing.Point[]]@([Drawing.Point]::new(10,10),[Drawing.Point]::new(19,45),[Drawing.Point]::new(26,29),[Drawing.Point]::new(42,25)))
    $g.FillPolygon($orange,[Drawing.Point[]]@([Drawing.Point]::new(54,54),[Drawing.Point]::new(45,19),[Drawing.Point]::new(38,35),[Drawing.Point]::new(22,39)))
    $stream=[IO.MemoryStream]::new()
    $bmp.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
    [pscustomobject]@{ Size = $px; Data = $stream.ToArray() }
    foreach ($object in @($stream,$dark,$green,$orange,$path,$g,$bmp)) { $object.Dispose() }
}
$destination = Join-Path $PSScriptRoot '..\src\pointer.ico'
$writer = [IO.BinaryWriter]::new([IO.File]::Create($destination))
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$frames.Count)
    $offset=6+16*$frames.Count
    foreach ($frame in $frames) {
        $writer.Write([byte]($frame.Size%256))
        $writer.Write([byte]($frame.Size%256))
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$frame.Data.Length)
        $writer.Write([uint32]$offset)
        $offset += $frame.Data.Length
    }
    foreach ($frame in $frames) { $writer.Write([byte[]]$frame.Data) }
} finally { $writer.Dispose() }
