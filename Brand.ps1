$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$assets=Join-Path $PSScriptRoot 'src\Liqvessa.Studio\Assets'
function New-Canvas([int]$width,[int]$height) {
    $script:bitmap=[Drawing.Bitmap]::new($width,$height)
    $script:g=[Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode='AntiAlias'
    $g.InterpolationMode='HighQualityBicubic'
}
function New-Gradient($first,$last,$degrees) {
    [Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Rectangle]::new(0,0,$bitmap.Width,$bitmap.Height),[Drawing.ColorTranslator]::FromHtml($first),[Drawing.ColorTranslator]::FromHtml($last),[single]$degrees)
}
function Add-Facet($coords,$from,$to,$degrees){
    $points=for($i=0;$i -lt $coords.Length;$i+=2){[Drawing.Point]::new($coords[$i],$coords[$i+1])}
    $brush=New-Gradient $from $to $degrees
    $g.FillPolygon($brush,[Drawing.Point[]]$points)
    $brush.Dispose()
}
New-Canvas 512 512
$p=[Drawing.Drawing2D.GraphicsPath]::new()
$p.AddArc(6,6,226,226,180,90)
$p.AddArc(280,6,226,226,270,90)
$p.AddArc(280,280,226,226,0,90)
$p.AddArc(6,280,226,226,90,90)
$p.CloseFigure()
$g.FillPath((New-Gradient '#343884' '#0B0824' 65),$p)
$g.DrawPath([Drawing.Pen]::new((New-Gradient '#BEEFFF' '#7445E5' 70),8),$p)
Add-Facet @(127,119,235,66,235,307,127,411) '#99FAFF' '#3830EB' 75
Add-Facet @(127,119,235,66,183,321,127,411) '#FAFFFF' '#4CACFF' 90
Add-Facet @(127,411,235,307,435,307,365,411) '#44CEFF' '#FA76FF' 22
Add-Facet @(127,411,235,307,435,307,245,352) '#7B70FE' '#FDF3FF' 5
Add-Facet @(127,411,245,352,435,307,365,411) '#5336D7' '#F2A5FF' 5
$g.Dispose()
$logo=$bitmap
$logo.Save("$assets\Liqvessa.png",[Drawing.Imaging.ImageFormat]::Png)
$sizes=16,20,24,32,40,48,64,96,128,256
$writer=[IO.BinaryWriter]::new([IO.File]::Create("$assets\Liqvessa.ico"))
$writer.Write([uint16]0)
$writer.Write([uint16]1)
$writer.Write([uint16]$sizes.Length)
$offset=6+16*$sizes.Length
$streams=foreach($n in $sizes){
    New-Canvas $n $n
    $g.DrawImage($logo,0,0,$n,$n)
    $buf=[IO.MemoryStream]::new()
    $bitmap.Save($buf,[Drawing.Imaging.ImageFormat]::Png)
    $writer.Write([byte]($n%256))
    $writer.Write([byte]($n%256))
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]32)
    $writer.Write([int]$buf.Length)
    $writer.Write([int]$offset)
    $offset+=$buf.Length
    $g.Dispose()
    $bitmap.Dispose()
    $buf
}
foreach($buf in $streams){$writer.Write($buf.ToArray());$buf.Dispose()}
$writer.Dispose()
function Add-Waves([int]$y){
    foreach($strand in 0,1,2){
        $color=@('#4BDEFF','#A882FF','#FC90E5')[$strand]
        for($i=0;$i -le 96;$i++){
            $c=[Drawing.ColorTranslator]::FromHtml($color)
            $alpha=if($i%96 -eq 0){220}else{[int](12+95*[Math]::Pow([Math]::Cos($i*.049),8))}
            $pen=[Drawing.Pen]::new([Drawing.Color]::FromArgb($alpha,$c),2)
            $g.DrawBezier($pen,-30,($y+85*$strand+$i),($bitmap.Width*.42),($y-540+165*$strand+$i*.12),($bitmap.Width*.61),($y+450-230*$strand-$i),($bitmap.Width+40),($y-140+$i*1.6))
            $pen.Dispose()
        }
    }
}
New-Canvas 1440 600
$g.FillRectangle((New-Gradient '#111747' '#200C39' 30),0,0,1440,600)
Add-Waves 280
$bitmap.Save("$assets\Prism.png",[Drawing.Imaging.ImageFormat]::Png)
$g.Dispose()
New-Canvas 492 942
$g.FillRectangle((New-Gradient '#101432' '#211149' 80),0,0,492,942)
Add-Waves 645
$g.DrawImage($logo,158,142,176,176)
$font=[Drawing.Font]::new('Segoe UI',56,[Drawing.FontStyle]::Bold,[Drawing.GraphicsUnit]::Pixel)
$g.DrawString('Liqvessa',$font,[Drawing.Brushes]::White,[single]((492-$g.MeasureString('Liqvessa',$font).Width)/2),[single]330)
$bitmap.Save("$PSScriptRoot\installer\Liqvessa.bmp",[Drawing.Imaging.ImageFormat]::Bmp)
$g.Dispose()
New-Canvas 165 165
$g.Clear([Drawing.Color]::White)
$g.DrawImage($logo,8,8,149,149)
$bitmap.Save("$PSScriptRoot\installer\LiqvessaSmall.bmp",[Drawing.Imaging.ImageFormat]::Bmp)
$g.Dispose()
$logo.Dispose()
