param([string]$Source = (Join-Path $PSScriptRoot 'assets/vehicle-design/app-mark-final.png'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$original = [Drawing.Bitmap]::new($Source)
try {
    $frames = @()
    foreach ($size in @(16, 20, 24, 32, 48, 64, 128, 256, 512)) {
        $frame = [Drawing.Bitmap]::new($size, $size, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $graphics = [Drawing.Graphics]::FromImage($frame)
        try {
            $graphics.Clear([Drawing.Color]::Transparent)
            $graphics.CompositingMode = [Drawing.Drawing2D.CompositingMode]::SourceCopy
            $graphics.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $graphics.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $graphics.DrawImage($original, [Drawing.Rectangle]::new(0, 0, $size, $size))
            if ($size -eq 512) { $frame.Save((Join-Path $PSScriptRoot 'Egorika.png'), [Drawing.Imaging.ImageFormat]::Png) }
            else {
                $memory = [IO.MemoryStream]::new()
                try { $frame.Save($memory, [Drawing.Imaging.ImageFormat]::Png); $frames += @{ Size = $size; Data = $memory.ToArray() } }
                finally { $memory.Dispose() }
            }
        } finally { $graphics.Dispose(); $frame.Dispose() }
    }
    $stream = [IO.File]::Create((Join-Path $PSScriptRoot 'Egorika.ico'))
    $writer = [IO.BinaryWriter]::new($stream)
    try {
        $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$frames.Count)
        $offset = 6 + 16 * $frames.Count
        foreach ($frame in $frames) {
            $writer.Write([byte]($frame.Size % 256)); $writer.Write([byte]($frame.Size % 256))
            $writer.Write([byte]0); $writer.Write([byte]0); $writer.Write([uint16]1); $writer.Write([uint16]32)
            $writer.Write([uint32]$frame.Data.Length); $writer.Write([uint32]$offset); $offset += $frame.Data.Length
        }
        foreach ($frame in $frames) { $writer.Write([byte[]]$frame.Data) }
    } finally { $writer.Dispose() }
} finally { $original.Dispose() }
