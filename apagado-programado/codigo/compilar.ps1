# Crea "Apagado programado.exe" en la carpeta de arriba. No hace falta instalar nada.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

# Icono: simbolo de encendido blanco sobre un circulo azul, en varios tamanos.
$tamanos = 16, 32, 48, 256
$imagenes = foreach ($t in $tamanos) {
    $bmp = New-Object System.Drawing.Bitmap $t, $t
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $azul = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(37, 99, 235))
    $g.FillEllipse($azul, 0, 0, $t - 1, $t - 1)
    $lapiz = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), ([single]($t * 0.09))
    $lapiz.StartCap = 'Round'; $lapiz.EndCap = 'Round'
    $g.DrawArc($lapiz, [single]($t * 0.27), [single]($t * 0.29), [single]($t * 0.46), [single]($t * 0.46), [single]-50, [single]280)
    $g.DrawLine($lapiz, [single]($t * 0.5), [single]($t * 0.2), [single]($t * 0.5), [single]($t * 0.48))
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    , $ms.ToArray()
}
$ico = Join-Path $PSScriptRoot 'icono.ico'
$w = New-Object System.IO.BinaryWriter ([System.IO.File]::Create($ico))
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$tamanos.Count)
$pos = 6 + 16 * $tamanos.Count
for ($i = 0; $i -lt $tamanos.Count; $i++) {
    $lado = [byte]($tamanos[$i] % 256)
    $w.Write($lado); $w.Write($lado); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$imagenes[$i].Length); $w.Write([uint32]$pos)
    $pos += $imagenes[$i].Length
}
foreach ($img in $imagenes) { $w.Write([byte[]]$img) }
$w.Close()

$exe = Join-Path (Split-Path $PSScriptRoot) 'Apagado programado.exe'
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:winexe /optimize+ /codepage:65001 "/win32icon:$ico" "/out:$exe" /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll (Join-Path $PSScriptRoot 'Apagado.cs')
if ($LASTEXITCODE -ne 0) { throw 'No se ha podido compilar.' }
"Creado: $exe"
