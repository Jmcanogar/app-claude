# Crea "A Punto.exe" en la carpeta de arriba y pasa las pruebas. No hace falta instalar nada.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

# Icono: un mando de ajuste girado casi al máximo.
$tamanos = 16, 32, 48, 256
$imagenes = foreach ($t in $tamanos) {
    $bmp = New-Object System.Drawing.Bitmap $t, $t
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $verde = [System.Drawing.Color]::FromArgb(79, 209, 176)
    $oscuro = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(18, 54, 47))
    $g.FillEllipse($oscuro, 0, 0, $t - 1, $t - 1)
    $lapiz = New-Object System.Drawing.Pen $verde, ([single]($t * 0.1))
    $lapiz.StartCap = 'Round'; $lapiz.EndCap = 'Round'
    $g.DrawArc($lapiz, [single]($t * 0.2), [single]($t * 0.2), [single]($t * 0.6), [single]($t * 0.6), [single]135, [single]270)
    $lapiz.Color = [System.Drawing.Color]::White
    $g.DrawLine($lapiz, [single]($t * 0.5), [single]($t * 0.5), [single]($t * 0.62), [single]($t * 0.38))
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

$exe = Join-Path (Split-Path $PSScriptRoot) 'A Punto.exe'
$net = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$opciones = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001', "/lib:$net\WPF",
    "/win32icon:$ico", "/win32manifest:$PSScriptRoot\app.manifest", "/resource:$PSScriptRoot\Ventana.xaml,Ventana.xaml", "/resource:$ico,icono.ico",
    "/out:$exe", '/r:System.dll', '/r:System.Core.dll', '/r:System.Xaml.dll', '/r:System.Xml.dll', '/r:System.Xml.Linq.dll', '/r:System.ServiceProcess.dll',
    '/r:WindowsBase.dll', '/r:PresentationCore.dll', '/r:PresentationFramework.dll')
& "$net\csc.exe" $opciones "$PSScriptRoot\Motor.cs" "$PSScriptRoot\Catalogo.cs" "$PSScriptRoot\Ventana.cs" "$PSScriptRoot\Pruebas.cs"
if ($LASTEXITCODE -ne 0) { throw 'No se ha podido compilar.' }

# Las pruebas no necesitan permisos de administrador ni cambian ajustes de Windows.
$env:__COMPAT_LAYER = 'RunAsInvoker'
$informe = Join-Path $env:TEMP "a-punto-pruebas-$PID.txt"
$p = Start-Process $exe -ArgumentList '--probar', "`"$informe`"" -PassThru -Wait
if (-not (Test-Path $informe)) { throw 'Las pruebas no han llegado a terminar.' }
Get-Content $informe -Encoding UTF8 | Where-Object { $p.ExitCode -ne 0 -or $_ -notlike 'bien*' }
if ($p.ExitCode -ne 0) { throw 'Alguna prueba ha fallado.' }
"Creado: $exe"
