# Crea la app en la carpeta de arriba y pasa las pruebas. No hace falta instalar nada.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$nombre = 'Organizador de descargas'

# Icono: una bandeja con una flecha que baja a ella.
$tamanos = 16, 32, 48, 256
$imagenes = foreach ($t in $tamanos) {
    $bmp = New-Object System.Drawing.Bitmap $t, $t
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $fondo = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(173, 67, 22))
    $g.FillEllipse($fondo, 0, 0, $t - 1, $t - 1)
    $l = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), ([single]($t * 0.085))
    $l.StartCap = 'Round'; $l.EndCap = 'Round'; $l.LineJoin = 'Round'
    $p = { param($x, $y) New-Object System.Drawing.PointF ([single]($t * $x)), ([single]($t * $y)) }
    $g.DrawLines($l, [System.Drawing.PointF[]]@((& $p .26 .56), (& $p .26 .73), (& $p .74 .73), (& $p .74 .56)))
    $g.DrawLine($l, (& $p .5 .22), (& $p .5 .55))
    $g.DrawLines($l, [System.Drawing.PointF[]]@((& $p .37 .43), (& $p .5 .56), (& $p .63 .43)))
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

$exe = Join-Path (Split-Path $PSScriptRoot) "$nombre.exe"
$net = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$opciones = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001', "/lib:$net\WPF", "/win32icon:$ico", "/win32manifest:$PSScriptRoot\app.manifest",
    "/resource:$PSScriptRoot\Ventana.xaml,Ventana.xaml", "/resource:$PSScriptRoot\Estilo.xaml,Estilo.xaml", "/resource:$ico,icono.ico", "/out:$exe",
    '/r:System.dll', '/r:System.Core.dll', '/r:System.Xaml.dll', '/r:System.Xml.dll', '/r:System.Xml.Linq.dll', '/r:System.Windows.Forms.dll', '/r:WindowsBase.dll', '/r:PresentationCore.dll', '/r:PresentationFramework.dll')
& "$net\csc.exe" $opciones (Get-ChildItem $PSScriptRoot -Filter *.cs).FullName
if ($LASTEXITCODE -ne 0) { throw 'No se ha podido compilar.' }

$informe = Join-Path $env:TEMP "pruebas-$PID.txt"
$p = Start-Process $exe -ArgumentList '--probar', "`"$informe`"" -PassThru -Wait
if (-not (Test-Path $informe)) { throw 'Las pruebas no han llegado a terminar.' }
Get-Content $informe -Encoding UTF8
Remove-Item -LiteralPath $informe
if ($p.ExitCode -ne 0) { throw 'Alguna prueba ha fallado.' }
"Creado: $exe"
