param(
    [Parameter(Mandatory = $true)]
    [string]$Source,

    [Parameter(Mandatory = $true)]
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$iconBytes = [System.IO.File]::ReadAllBytes($Source)
$entryCount = [BitConverter]::ToUInt16($iconBytes, 4)
$largestFrame = $null

for ($index = 0; $index -lt $entryCount; $index++) {
    $entryOffset = 6 + 16 * $index
    $width = [int]$iconBytes[$entryOffset]
    $height = [int]$iconBytes[$entryOffset + 1]
    if ($width -eq 0) { $width = 256 }
    if ($height -eq 0) { $height = 256 }

    $frame = @{
        Width = $width
        Height = $height
        Size = [BitConverter]::ToUInt32($iconBytes, $entryOffset + 8)
        Offset = [BitConverter]::ToUInt32($iconBytes, $entryOffset + 12)
    }

    if ($null -eq $largestFrame -or $frame.Width * $frame.Height -gt $largestFrame.Width * $largestFrame.Height) {
        $largestFrame = $frame
    }
}

if ($null -eq $largestFrame) {
    throw "No image frames found in '$Source'."
}

$frameBytes = [byte[]]::new($largestFrame.Size)
[Array]::Copy($iconBytes, $largestFrame.Offset, $frameBytes, 0, $largestFrame.Size)
$frameStream = [System.IO.MemoryStream]::new($frameBytes)
$sourceBitmap = $null

try {
    $sourceBitmap = [System.Drawing.Bitmap]::new($frameStream)
    $densities = @{
        'mipmap-mdpi' = 48
        'mipmap-hdpi' = 72
        'mipmap-xhdpi' = 96
        'mipmap-xxhdpi' = 144
        'mipmap-xxxhdpi' = 192
    }

    foreach ($density in $densities.Keys) {
        $size = $densities[$density]
        $directory = Join-Path $OutputDirectory $density
        [System.IO.Directory]::CreateDirectory($directory) | Out-Null

        $bitmap = [System.Drawing.Bitmap]::new($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        try {
            $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
            $graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
            $graphics.DrawImage($sourceBitmap, 0, 0, $size, $size)
            $bitmap.Save((Join-Path $directory 'radio.png'), [System.Drawing.Imaging.ImageFormat]::Png)
        }
        finally {
            $graphics.Dispose()
            $bitmap.Dispose()
        }
    }
}
finally {
    if ($null -ne $sourceBitmap) { $sourceBitmap.Dispose() }
    $frameStream.Dispose()
}