param([string]$OutputPath = (Join-Path $PSScriptRoot "..\src\MaterialSteam.App\Assets\MaterialSteam.ico"))

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$sizes = @(16, 24, 32, 48, 64, 128, 256)
$frames = @()
foreach ($size in $sizes) {
    $bitmap = [System.Drawing.Bitmap]::new($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.Clear([System.Drawing.Color]::Transparent)
    $pad = [Math]::Max(1, $size * 0.04)
    $background = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(255, 102, 80, 190))
    $graphics.FillEllipse($background, $pad, $pad, $size - 2 * $pad, $size - 2 * $pad)
    $penWidth = [Math]::Max(1.4, $size * 0.075)
    $pen = [System.Drawing.Pen]::new([System.Drawing.Color]::White, $penWidth)
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $graphics.DrawLine($pen, $size * 0.28, $size * 0.61, $size * 0.55, $size * 0.47)
    $graphics.DrawLine($pen, $size * 0.55, $size * 0.47, $size * 0.73, $size * 0.30)
    $graphics.DrawEllipse($pen, $size * 0.18, $size * 0.53, $size * 0.22, $size * 0.22)
    $graphics.DrawEllipse($pen, $size * 0.55, $size * 0.14, $size * 0.28, $size * 0.28)
    $stream = [System.IO.MemoryStream]::new()
    $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
    $frames += ,$stream.ToArray()
    $pen.Dispose(); $background.Dispose(); $graphics.Dispose(); $bitmap.Dispose(); $stream.Dispose()
}
$directory = Split-Path -Parent $OutputPath
[System.IO.Directory]::CreateDirectory($directory) | Out-Null
$file = [System.IO.File]::Create($OutputPath)
$writer = [System.IO.BinaryWriter]::new($file)
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$frames.Count)
$offset = 6 + (16 * $frames.Count)
for ($i = 0; $i -lt $frames.Count; $i++) {
    $size = $sizes[$i]
    $writer.Write([byte]$(if ($size -eq 256) { 0 } else { $size }))
    $writer.Write([byte]$(if ($size -eq 256) { 0 } else { $size }))
    $writer.Write([byte]0); $writer.Write([byte]0); $writer.Write([uint16]1); $writer.Write([uint16]32)
    $writer.Write([uint32]$frames[$i].Length); $writer.Write([uint32]$offset)
    $offset += $frames[$i].Length
}
foreach ($frame in $frames) { $writer.Write($frame) }
$writer.Dispose(); $file.Dispose()
Write-Output $OutputPath
