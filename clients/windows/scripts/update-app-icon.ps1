$ErrorActionPreference = 'Stop'

if (-not $IsWindows -and $PSVersionTable.PSVersion.Major -ge 6) {
    throw 'The Windows app icon must be generated on Windows.'
}

$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$sourcePath = Join-Path $repositoryRoot 'assets/branding/app_icon.png'
$targetPath = Join-Path $repositoryRoot 'clients/windows/src/Park.App/Branding/app.ico'
if (-not (Test-Path -LiteralPath $sourcePath -PathType Leaf)) {
    throw "Missing icon source: $sourcePath"
}

Add-Type -AssemblyName System.Drawing
$source = [System.Drawing.Bitmap]::new($sourcePath)
try {
    if ($source.Width -ne $source.Height) {
        throw 'The app icon source must be square.'
    }

    $sizes = @(16, 24, 32, 48, 64, 128, 256)
    $pngImages = [System.Collections.Generic.List[byte[]]]::new()
    foreach ($size in $sizes) {
        $bitmap = [System.Drawing.Bitmap]::new(
            $size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        try {
            $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
            try {
                $graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
                $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
                $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
                $graphics.DrawImage($source, 0, 0, $size, $size)
                $memory = [System.IO.MemoryStream]::new()
                try {
                    $bitmap.Save($memory, [System.Drawing.Imaging.ImageFormat]::Png)
                    $pngImages.Add($memory.ToArray())
                }
                finally { $memory.Dispose() }
            }
            finally { $graphics.Dispose() }
        }
        finally { $bitmap.Dispose() }
    }

    $stream = [System.IO.File]::Create($targetPath)
    try {
        $writer = [System.IO.BinaryWriter]::new($stream)
        try {
            $writer.Write([UInt16]0)
            $writer.Write([UInt16]1)
            $writer.Write([UInt16]$sizes.Length)
            $offset = 6 + (16 * $sizes.Length)
            for ($index = 0; $index -lt $sizes.Length; $index++) {
                $size = $sizes[$index]
                $bytes = $pngImages[$index]
                $dimension = if ($size -eq 256) { [byte]0 } else { [byte]$size }
                $writer.Write($dimension)
                $writer.Write($dimension)
                $writer.Write([byte]0)
                $writer.Write([byte]0)
                $writer.Write([UInt16]1)
                $writer.Write([UInt16]32)
                $writer.Write([UInt32]$bytes.Length)
                $writer.Write([UInt32]$offset)
                $offset += $bytes.Length
            }
            foreach ($bytes in $pngImages) { $writer.Write($bytes) }
        }
        finally { $writer.Dispose() }
    }
    finally { $stream.Dispose() }
}
finally { $source.Dispose() }

Get-Item -LiteralPath $targetPath | Select-Object FullName, Length
