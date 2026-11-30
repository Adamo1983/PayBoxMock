<#
  Genera src/PayBoxMock/Icona/PayBoxMock.ico dall'immagine di Adamo, src/PayBoxMock/Icona/PayBoxVne.png
  (la VNE bianca su fondo viola, 111 x 127, 30/11/2026).

  L'immagine non si ritocca: si porta a quadrato allungando il fondo viola ai lati e si scala in tutte le
  misure. L'icona e' generata: se cambia il PNG si rilancia questo script, non si modifica il file .ico.
    powershell -ExecutionPolicy Bypass -File tools\genera-icona.ps1 [-Anteprima <cartella>]

  Misure: 16, 20, 24, 32, 40, 48 in BMP a 32 bit (le leggono tutti), 64, 128, 256 in PNG.
  Solo Windows PowerShell 5.1 e System.Drawing: niente da installare.
#>
param(
    [string]$Sorgente = (Join-Path $PSScriptRoot "..\src\PayBoxMock\Icona\PayBoxVne.png"),
    [string]$Uscita = (Join-Path $PSScriptRoot "..\src\PayBoxMock\Icona\PayBoxMock.ico"),
    [string]$Anteprima = ""
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

if (-not (Test-Path $Sorgente)) { throw "Non trovo l'immagine: $Sorgente" }
$misure = @(16, 20, 24, 32, 40, 48, 64, 128, 256)

# ----------------------------------------------------------------- a quadrato, col colore del fondo
$originale = New-Object System.Drawing.Bitmap $Sorgente
$fondo = $originale.GetPixel(0, 0)
$lato = [math]::Max($originale.Width, $originale.Height)
$quadrato = New-Object System.Drawing.Bitmap $lato, $lato, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [System.Drawing.Graphics]::FromImage($quadrato)
$g.Clear($fondo)
$g.DrawImageUnscaled($originale, [int](($lato - $originale.Width) / 2), [int](($lato - $originale.Height) / 2))
$g.Dispose()
$originale.Dispose()

function Scala([System.Drawing.Bitmap]$immagine, [int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    # WrapMode TileFlipXY: niente alone chiaro sui bordi quando si scala.
    $attributi = New-Object System.Drawing.Imaging.ImageAttributes
    $attributi.SetWrapMode([System.Drawing.Drawing2D.WrapMode]::TileFlipXY)
    $g.DrawImage($immagine, (New-Object System.Drawing.Rectangle 0, 0, $s, $s), 0, 0, $immagine.Width, $immagine.Height, [System.Drawing.GraphicsUnit]::Pixel, $attributi)
    $attributi.Dispose()
    $g.Dispose()
    return $bmp
}

function ComePng([System.Drawing.Bitmap]$bmp) {
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    return , $ms.ToArray()
}

# BMP a 32 bit come lo vuole un file .ico: BITMAPINFOHEADER con l'altezza doppia, righe dal basso,
# BGRA non premoltiplicato, poi la maschera AND a 1 bit (tutta a zero: decide l'alfa).
function ComeDib([System.Drawing.Bitmap]$bmp) {
    $s = $bmp.Width
    $rigaMaschera = [int]([math]::Ceiling($s / 32.0) * 4)
    $ms = New-Object System.IO.MemoryStream
    $w = New-Object System.IO.BinaryWriter $ms
    $w.Write([int]40); $w.Write([int]$s); $w.Write([int]($s * 2)); $w.Write([int16]1); $w.Write([int16]32)
    $w.Write([int]0); $w.Write([int]($s * $s * 4 + $rigaMaschera * $s)); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0)
    for ($y = $s - 1; $y -ge 0; $y--) {
        for ($x = 0; $x -lt $s; $x++) {
            $c = $bmp.GetPixel($x, $y)
            $w.Write([byte]$c.B); $w.Write([byte]$c.G); $w.Write([byte]$c.R); $w.Write([byte]$c.A)
        }
    }
    $w.Write((New-Object byte[] ($rigaMaschera * $s)))
    $w.Flush()
    return , $ms.ToArray()
}

$immagini = @()
foreach ($s in $misure) {
    $bmp = Scala $quadrato $s
    if ($Anteprima -ne "") {
        New-Item -ItemType Directory -Force -Path $Anteprima | Out-Null
        $bmp.Save((Join-Path $Anteprima "icona-$s.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    }
    $dati = if ($s -le 48) { ComeDib $bmp } else { ComePng $bmp }
    $immagini += , @($s, $dati)
    $bmp.Dispose()
}
$quadrato.Dispose()

# ----------------------------------------------------------------- il file .ico
$ms = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $ms
$w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$immagini.Count)
$posizione = 6 + 16 * $immagini.Count
foreach ($i in $immagini) {
    $s = $i[0]; $dati = $i[1]
    $l = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$l); $w.Write([byte]$l); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([int16]1); $w.Write([int16]32); $w.Write([int]$dati.Length); $w.Write([int]$posizione)
    $posizione += $dati.Length
}
foreach ($i in $immagini) { $w.Write([byte[]]$i[1]) }
$w.Flush()

$percorso = [System.IO.Path]::GetFullPath($Uscita)
[System.IO.File]::WriteAllBytes($percorso, $ms.ToArray())
Write-Output ("Icona scritta: {0} ({1} misure, {2} byte)" -f $percorso, $immagini.Count, $ms.Length)
