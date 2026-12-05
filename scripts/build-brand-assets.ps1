# Marka görsellerini tek kaynaktan üretir: src/SsayCare.App/Themes/Brand.xaml içindeki "Brand.LogoDrawing".
# Çıktılar repoya eklenir (derleme bu betiğe bağlı değildir); logo değişince betiği yeniden çalıştırın:
#   powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-brand-assets.ps1
#   assets/brand/simurg.ico          uygulama, tray ve kurulum simgesi (16-256 px, PNG sıkıştırmalı)
#   assets/brand/logo-512.png          belge / mağaza görseli
#   installer/assets/banner.bmp        WixUI üst şeridi (493x58)
#   installer/assets/dialog.bmp        WixUI hoş geldiniz / bitti görseli (493x312)
# WPF STA iş parçacığı ister: Windows PowerShell 5.1 varsayılan olarak STA'dır.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase

$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$brandDir = Join-Path $root 'assets\brand'
$installerDir = Join-Path $root 'installer\assets'
New-Item -ItemType Directory -Force $brandDir, $installerDir | Out-Null

$xaml = [IO.File]::ReadAllText((Join-Path $root 'src\SsayCare.App\Themes\Brand.xaml'))
$brand = [Windows.Markup.XamlReader]::Parse($xaml)
$logo = $brand['Brand.LogoDrawing']
$hero = $brand['Brand.HeroGradient']

function New-Visual([int]$width, [int]$height, [scriptblock]$draw) {
    $visual = New-Object Windows.Media.DrawingVisual
    $dc = $visual.RenderOpen()
    & $draw $dc
    $dc.Close()
    $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new($width, $height, 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    return $bitmap
}

function Get-LogoBitmap([int]$size) {
    $scale = $size / 256.0
    New-Visual $size $size {
        param($dc)
        $dc.PushTransform(([Windows.Media.ScaleTransform]::new($scale, $scale)))
        $dc.DrawDrawing($logo)
        $dc.Pop()
    }.GetNewClosure()
}

function Get-PngBytes($bitmap) {
    $encoder = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = New-Object IO.MemoryStream
    $encoder.Save($stream)
    return , $stream.ToArray()
}

function Save-Bmp($bitmap, [string]$path) {
    # WixUI 24 bit BMP bekler; saydamlık beyaza düzleştirilir.
    $flat = [Windows.Media.Imaging.FormatConvertedBitmap]::new($bitmap, [Windows.Media.PixelFormats]::Bgr24, $null, 0)
    $encoder = New-Object Windows.Media.Imaging.BmpBitmapEncoder
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($flat))
    $file = [IO.File]::Create($path)
    try { $encoder.Save($file) } finally { $file.Dispose() }
}

# --- .ico: ICONDIR + ICONDIRENTRY[] + PNG yükleri (Windows Vista+ tüm boyutlarda PNG kabul eder).
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = foreach ($size in $sizes) { , (Get-PngBytes (Get-LogoBitmap $size)) }
$ico = New-Object IO.MemoryStream
$writer = [IO.BinaryWriter]::new($ico)
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
$offset = 6 + (16 * $sizes.Count)
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dimension = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $writer.Write([byte]$dimension); $writer.Write([byte]$dimension)
    $writer.Write([byte]0); $writer.Write([byte]0)
    $writer.Write([uint16]1); $writer.Write([uint16]32)
    $writer.Write([uint32]$images[$i].Length); $writer.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($image in $images) { $writer.Write($image) }
$writer.Flush()
[IO.File]::WriteAllBytes((Join-Path $brandDir 'simurg.ico'), $ico.ToArray())
[IO.File]::WriteAllBytes((Join-Path $brandDir 'logo-512.png'), (Get-PngBytes (Get-LogoBitmap 512)))

# --- WixUI şeridi: beyaz zemin (sistem metni siyah yazılır), sağda logo, altta ince marka çizgisi.
$banner = New-Visual 493 58 {
    param($dc)
    $dc.DrawRectangle([Windows.Media.Brushes]::White, $null, ([Windows.Rect]::new(0, 0, 493, 58)))
    $dc.DrawRectangle($brand['Brand.FireGradientHorizontal'], $null, ([Windows.Rect]::new(0, 55, 493, 3)))
    $dc.PushTransform(([Windows.Media.TranslateTransform]::new(437, 7)))
    $dc.PushTransform(([Windows.Media.ScaleTransform]::new(42 / 256.0, 42 / 256.0)))
    $dc.DrawDrawing($logo)
    $dc.Pop(); $dc.Pop()
}
Save-Bmp $banner (Join-Path $installerDir 'banner.bmp')

# --- WixUI hoş geldiniz / bitti: solda degrade panel ve logo, sağ taraf metin için beyaz.
$dialog = New-Visual 493 312 {
    param($dc)
    $dc.DrawRectangle([Windows.Media.Brushes]::White, $null, ([Windows.Rect]::new(0, 0, 493, 312)))
    $dc.DrawRectangle($hero, $null, ([Windows.Rect]::new(0, 0, 164, 312)))
    $dc.PushTransform(([Windows.Media.TranslateTransform]::new(32, 106)))
    $dc.PushTransform(([Windows.Media.ScaleTransform]::new(100 / 256.0, 100 / 256.0)))
    $dc.DrawDrawing($logo)
    $dc.Pop(); $dc.Pop()
}
Save-Bmp $dialog (Join-Path $installerDir 'dialog.bmp')

Get-ChildItem $brandDir, $installerDir -File | ForEach-Object { "{0,8:N0} B  {1}" -f $_.Length, $_.FullName }
