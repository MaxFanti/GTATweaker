param([string]$IcoOut, [string]$PreviewOut)
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase

function Color($hex) { [System.Windows.Media.ColorConverter]::ConvertFromString($hex) }
function Brush($hex) { $b = New-Object System.Windows.Media.SolidColorBrush (Color $hex); $b.Freeze(); $b }

# Значок GTATweaker.

function Render([int]$S) {
    $dv = New-Object System.Windows.Media.DrawingVisual
    $dc = $dv.RenderOpen()
    $k = $S / 256.0

    $dc.PushTransform([System.Windows.Media.ScaleTransform]::new($k,$k))
    $gradient = [System.Windows.Media.LinearGradientBrush]::new((Color '#F33964'), (Color '#AE1037'), 45)
    $dc.DrawRoundedRectangle($gradient, $null, [System.Windows.Rect]::new(0,0,256,256), 67, 67)
    $dc.DrawGeometry((Brush '#FFFFFF'), $null, [System.Windows.Media.Geometry]::Parse('M56,185 L105,72 H134 L85,185 Z M122,185 L171,72 H200 L151,185 Z'))
    $dc.Pop()
    $dc.Close()

    $rtb = New-Object System.Windows.Media.Imaging.RenderTargetBitmap $S, $S, 96, 96, ([System.Windows.Media.PixelFormats]::Pbgra32)
    $rtb.Render($dv); $rtb.Freeze()
    $rtb
}

function PngBytes($bmp) {
    $enc = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $enc.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $ms = New-Object System.IO.MemoryStream; $enc.Save($ms); $ms.ToArray()
}

# Кадр в формате BMP (для мелких размеров - так иконку понимает любой компонент Windows).
function BmpBytes($bmp, [int]$S) {
    $conv = New-Object System.Windows.Media.Imaging.FormatConvertedBitmap $bmp, ([System.Windows.Media.PixelFormats]::Bgra32), $null, 0
    $stride = $S * 4
    $px = New-Object byte[] ($stride * $S)
    $conv.CopyPixels($px, $stride, 0)
    $ms = New-Object System.IO.MemoryStream; $bw = New-Object System.IO.BinaryWriter $ms
    $bw.Write([int]40); $bw.Write([int]$S); $bw.Write([int]($S * 2)); $bw.Write([int16]1); $bw.Write([int16]32)
    $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0)
    for ($y = $S - 1; $y -ge 0; $y--) { $bw.Write($px, $y * $stride, $stride) }      # строки снизу вверх
    $maskStride = [int]([math]::Ceiling($S / 32.0) * 4)
    $bw.Write((New-Object byte[] ($maskStride * $S)))                                # маска: прозрачность задаёт альфа-канал
    $bw.Flush(); $ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$frames = @{}
foreach ($s in $sizes) { $frames[$s] = Render $s }

$data = @{}
foreach ($s in $sizes) { if ($s -ge 64) { $data[$s] = [byte[]](PngBytes $frames[$s]) } else { $data[$s] = [byte[]](BmpBytes $frames[$s] $s) } }

$fs = [System.IO.File]::Create($IcoOut); $w = New-Object System.IO.BinaryWriter $fs
$w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
foreach ($s in $sizes) {
    $bytes = [byte[]]$data[$s]
    $dim = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([int16]1); $w.Write([int16]32); $w.Write([int]$bytes.Length); $w.Write([int]$offset)
    $offset += $bytes.Length
}
foreach ($s in $sizes) { $w.Write([byte[]]$data[$s]) }
$w.Flush(); $fs.Close()

# Предпросмотр: крупно и в настоящих размерах на тёмном (панель задач) и светлом (обои) фоне.
$dv = New-Object System.Windows.Media.DrawingVisual; $dc = $dv.RenderOpen()
$dc.DrawRectangle((Brush '#1C1C1C'), $null, (New-Object System.Windows.Rect 0, 0, 640, 300))
$dc.DrawRectangle((Brush '#C9A27A'), $null, (New-Object System.Windows.Rect 0, 300, 640, 120))
$dc.DrawImage($frames[256], (New-Object System.Windows.Rect 22, 22, 256, 256))
$x = 310
foreach ($s in 128, 64, 48, 32, 24, 16) { $dc.DrawImage($frames[$s], (New-Object System.Windows.Rect $x, (278 - $s), $s, $s)); $x += $s + 14 }
$x = 22
foreach ($s in 128, 64, 48, 32, 24, 16) { $dc.DrawImage($frames[$s], (New-Object System.Windows.Rect $x, (410 - $s), $s, $s)); $x += $s + 18 }
$dc.Close()
$rtb = New-Object System.Windows.Media.Imaging.RenderTargetBitmap 640, 420, 96, 96, ([System.Windows.Media.PixelFormats]::Pbgra32)
$rtb.Render($dv)
[System.IO.File]::WriteAllBytes($PreviewOut, (PngBytes $rtb))
"ico: " + (Get-Item $IcoOut).Length + " байт, кадров " + $sizes.Count
