# src/YMM4Launcher/Assets/AppIcon.ico を作り直す。背景は透明で、文字だけを描く。
param(
    [string]$Output = (Join-Path $PSScriptRoot '..\src\YMM4Launcher\Assets\AppIcon.ico')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
# ライトとダークのどちらのタスクバーでも読める色としてアクセント色を使う
$color = [System.Drawing.Color]::FromArgb(255, 0x22, 0xA9, 0xE9)
$text = 'Y4'

function New-IconPng([int]$size) {
    $bitmap = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.Clear([System.Drawing.Color]::Transparent)
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit

        $family = New-Object System.Drawing.FontFamily 'Segoe UI'
        $path = New-Object System.Drawing.Drawing2D.GraphicsPath
        $format = [System.Drawing.StringFormat]::GenericTypographic
        $path.AddString($text, $family, [int][System.Drawing.FontStyle]::Bold, 100, (New-Object System.Drawing.PointF 0, 0), $format)

        # 文字の外形を枠いっぱいに合わせる。小さいサイズほど余白を詰める
        $bounds = $path.GetBounds()
        $margin = if ($size -le 24) { 0 } else { $size * 0.04 }
        $available = $size - $margin * 2
        $scale = [Math]::Min($available / $bounds.Width, $available / $bounds.Height)
        $matrix = New-Object System.Drawing.Drawing2D.Matrix
        $matrix.Translate(($size - $bounds.Width * $scale) / 2, ($size - $bounds.Height * $scale) / 2)
        $matrix.Scale($scale, $scale)
        $matrix.Translate(-$bounds.X, -$bounds.Y)
        $path.Transform($matrix)

        $brush = New-Object System.Drawing.SolidBrush $color
        $graphics.FillPath($brush, $path)
        $brush.Dispose(); $path.Dispose(); $family.Dispose(); $matrix.Dispose()

        $stream = New-Object System.IO.MemoryStream
        $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
        return , $stream.ToArray()
    }
    finally {
        $graphics.Dispose()
        $bitmap.Dispose()
    }
}

$images = foreach ($size in $sizes) { , (New-IconPng $size) }

$output = [System.IO.Path]::GetFullPath($Output)
$file = [System.IO.File]::Create($output)
$writer = New-Object System.IO.BinaryWriter $file
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $dimension = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
        $writer.Write([byte]$dimension)
        $writer.Write([byte]$dimension)
        $writer.Write([byte]0)
        $writer.Write([byte]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$images[$i].Length)
        $writer.Write([uint32]$offset)
        $offset += $images[$i].Length
    }
    foreach ($image in $images) { $writer.Write($image) }
}
finally {
    $writer.Dispose()
}

Write-Host "作成しました: $output"
