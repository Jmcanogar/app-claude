# Crea "Instalar Soundboard.exe" con la app tal como está, lo prueba y solo entonces sustituye al anterior.
param([string]$Origen = (Split-Path $PSScriptRoot))
$ErrorActionPreference = 'Stop'; $inicio = Get-Date
$aqui = $PSScriptRoot; $app = Split-Path $aqui; $t = "$aqui\trabajo"; $py = "$aqui\herramientas\python\Scripts\python.exe"
$archivos = 'app.py','audio.py','salida.py','bandeja.py','vbcable.py','copia.py','actualizar.py','temas.py','fondo.py','tablero.py','personalizar.py','arranque.py','comprobar.py','lateral.py','atajos.py','rapido.py','TUTORIAL.html','icono.ico','icono.png','rnnoise.dll','rnnoise-LICENSE.txt'
$numero = 1; if (Test-Path "$aqui\version.txt") { $numero = [int](Get-Content "$aqui\version.txt") + 1 }
$version = "1.$numero.0"; Write-Output "Creando la versión $version..."
# módulos de Python que la app no usa; quitarlos baja mucho el tamaño
$fuera = ('ssl','_ssl','_hashlib','unittest','pydoc','doctest','asyncio','multiprocessing','http','xml','xmlrpc','sqlite3','concurrent',
  'setuptools','pip','distutils','lib2to3','test','PIL','numpy.f2py','numpy.testing','numpy.random','numpy.fft','numpy.polynomial' | ForEach-Object { "--exclude-module $_" }) -join ' '
function Lanza([string]$programa, [string]$opciones, [string]$registro) {
  $extra = @{}
  if ($registro) { $extra = @{ NoNewWindow = $true; RedirectStandardError = "$registro.log"; RedirectStandardOutput = "$registro.out" } }
  $p = Start-Process -FilePath $programa -ArgumentList $opciones -PassThru @extra
  $null = $p.Handle  # sin esto, PowerShell pierde el código de salida de los que acaban pronto
  $p
}
function Espera($procesos, $segundos, $que) {
  foreach ($p in $procesos) { if (-not $p.WaitForExit($segundos * 1000)) { $p.Kill(); throw "$que ha tardado demasiado" }; if ($p.ExitCode -ne 0) { throw "$que ha fallado (código $($p.ExitCode))" } }
}
foreach ($k in 'final','prueba') {
  New-Item -ItemType Directory -Force "$t\$k\src" | Out-Null
  # rnnoise.dll reducido: sin los pesos que no usa y con los demás a 9 bits de precisión; suena igual
  foreach ($f in $archivos) { $de = "$Origen\$f"; if (-not (Test-Path $de)) { $de = "$app\$f" }; Copy-Item $de "$t\$k\src" -Force }
  Copy-Item "$aqui\rnnoise.dll" "$t\$k\src" -Force
  [IO.File]::WriteAllText("$t\$k\src\numero.txt", "$numero")  # así la app sabe qué versión es
}
& $py "$aqui\version_prueba.py" $t; if ($LASTEXITCODE) { throw 'No se ha podido preparar la copia de prueba' }
$v = "1,$numero,0,0"
[IO.File]::WriteAllText("$t\version.txt", "VSVersionInfo(ffi=FixedFileInfo(filevers=($v), prodvers=($v), mask=0x3f, flags=0, OS=0x40004, fileType=1, subtype=0, date=(0,0)), kids=[StringFileInfo([StringTable('0c0a04b0', [StringStruct('FileDescription','Soundboard'), StringStruct('ProductName','Soundboard'), StringStruct('FileVersion','$version'), StringStruct('ProductVersion','$version'), StringStruct('OriginalFilename','Soundboard.exe')])]), VarFileInfo([VarStruct('Translation',[0x0c0a,1200])])])")
$ps = foreach ($k in 'final','prueba') { $src = "$t\$k\src"
  Lanza $py "-m PyInstaller --noconfirm --debug noarchive $fuera --windowed --onedir --name Soundboard --icon `"$src\icono.ico`" --version-file `"$t\version.txt`" --add-data `"$src\icono.ico;.`" --add-data `"$src\icono.png;.`" --add-data `"$src\numero.txt;.`" --add-data `"$src\rnnoise-LICENSE.txt;.`" --add-binary `"$src\rnnoise.dll;.`" --collect-all soxr --collect-data customtkinter --distpath `"$t\$k\dist`" --workpath `"$t\$k\work`" --specpath `"$t\$k`" `"$src\app.py`"" "$t\$k\programa" }
Espera $ps 120 'Crear el programa'
foreach ($k in 'final','prueba') {  # versiones de PortAudio para otros procesadores, Mac o ASIO
  Get-ChildItem "$t\$k\dist\Soundboard\_internal\_sounddevice_data\portaudio-binaries" -File | Where-Object Name -ne 'libportaudio64bit.dll' | Remove-Item
}
$ps = @(foreach ($o in '','/DPrueba') { Lanza "$aqui\herramientas\inno\ISCC.exe" "/Q $o /DVersion=$version `"$aqui\soundboard.iss`"" "$t\inno$($o.Length)" })
$piezas = & $py "$aqui\piezas.py" "$t\final\dist\Soundboard"; if (($piezas -join ' ') -notmatch 'faltan: ninguna') { throw "Faltan piezas: $piezas" }
Espera $ps 90 'Crear el instalador'
Write-Output 'Probándolo...'
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'; $n = [char]0xF1; $raiz = "$t\Jos$([char]0xE9) Nu${n}ez"; $donde = "$raiz\Mi app"; $antes = $env:APPDATA; $lnk = [Environment]::GetFolderPath('Desktop') + '\Soundboard Prueba.lnk'
try {
  $env:APPDATA = "$raiz\Datos"; $datos = "$env:APPDATA\SoundboardPrueba"; New-Item -ItemType Directory -Force "$datos\sonidos" | Out-Null
  Remove-Item "$datos\informe.json" -ErrorAction SilentlyContinue
  $seg = [byte[]]::new(96044); $w = New-Object IO.BinaryWriter (New-Object IO.MemoryStream (,$seg))   # 1 s de tono
  $w.Write([Text.Encoding]::ASCII.GetBytes('RIFF')); $w.Write(96036); $w.Write([Text.Encoding]::ASCII.GetBytes('WAVEfmt ')); $w.Write(16); $w.Write([int16]1); $w.Write([int16]1); $w.Write(48000); $w.Write(96000); $w.Write([int16]2); $w.Write([int16]16); $w.Write([Text.Encoding]::ASCII.GetBytes('data')); $w.Write(96000)
  # el mismo tono declarado a 44100 Hz obliga a usar también el conversor de frecuencia
  for ($i = 0; $i -lt 48000; $i++) { $w.Write([int16](8000 * [math]::Sin($i * 0.05))) }; [IO.File]::WriteAllBytes("$datos\sonidos\Canci$([char]0xF3)n $n.wav", $seg); [BitConverter]::GetBytes(44100).CopyTo($seg, 24); [BitConverter]::GetBytes(88200).CopyTo($seg, 28); [IO.File]::WriteAllBytes("$datos\sonidos\otro.wav", $seg)
  foreach ($vez in 'instalar','actualizar con la app abierta') {
    Espera @(Lanza "$t\prueba\out\Instalar Soundboard.exe" "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /TASKS=escritorio /DIR=`"$donde`"") 60 $vez
    if (Get-Process Soundboard -ErrorAction SilentlyContinue | Where-Object Path -like "$donde\*") { throw 'La app no se ha cerrado al actualizar' }
    if (-not (Test-Path $lnk)) { throw 'No se ha creado el acceso directo' }
    Start-Process "$donde\Soundboard.exe" '--oculta'
    for ($i = 0; $i -lt 80 -and -not (Test-Path "$datos\informe.json"); $i++) { Start-Sleep -Milliseconds 250 }; Start-Sleep -Milliseconds 200
    if (-not (Test-Path "$datos\informe.json")) { throw "La app no arranca tras $vez" }
    $r = Get-Content "$datos\informe.json" -Raw -Encoding UTF8 | ConvertFrom-Json; Remove-Item "$datos\informe.json"
    if (-not ($r.ruido -and $r.bandeja -and @($r.suena).Count -eq 2 -and @($r.fallos).Count -eq 0 -and @($r.salida) -contains 'PrivateOutput')) { throw "Algo falla tras ${vez}: $($r | ConvertTo-Json -Compress)" }
    Write-Output "  bien: $vez y abrir"
  }
  # la app abierta encuentra una versión más nueva, la descarga, se cierra, se instala y se vuelve a abrir
  $web = "$t\prueba\web"; New-Item -ItemType Directory -Force $web | Out-Null; $vieja = Get-Process Soundboard | Where-Object Path -like "$donde\*"
  Copy-Item "$t\prueba\out\Instalar Soundboard.exe" "$web\Instalar-Soundboard.exe" -Force
  [IO.File]::WriteAllText("$web\version.json", (@{ numero = 9999; sha256 = (Get-FileHash "$web\Instalar-Soundboard.exe").Hash } | ConvertTo-Json))
  for ($i = 0; $i -lt 160 -and -not (Test-Path "$datos\informe.json"); $i++) { Start-Sleep -Milliseconds 250 }; Start-Sleep -Milliseconds 200
  if (-not (Test-Path "$datos\informe.json")) { throw 'La app no se actualiza sola' }
  $r = Get-Content "$datos\informe.json" -Raw -Encoding UTF8 | ConvertFrom-Json
  if ((Get-Process -Id $vieja.Id -ErrorAction SilentlyContinue) -or -not $r.actualizada -or @($r.fallos).Count) { throw "Algo falla al actualizarse sola: $($r | ConvertTo-Json -Compress)" }
  if ((Get-Item $run).GetValue('Soundboard Prueba') -ne "`"$donde\Soundboard.exe`" --oculta") { throw 'No queda puesta para abrirse con Windows' }
  Write-Output '  bien: actualizarse sola y volver a abrirse'
  Espera @(Lanza "$donde\unins000.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART') 60 'Desinstalar'; Start-Sleep 2
  if ((Test-Path "$donde\Soundboard.exe") -or (Test-Path $lnk)) { throw 'La desinstalación deja restos' }
  if (-not (Get-ChildItem "$datos\sonidos")) { throw 'La desinstalación ha borrado los sonidos' }
  if ((Get-Item $run).GetValue('Soundboard Prueba')) { throw 'Al desinstalar sigue abriéndose con Windows' }
  Write-Output '  bien: desinstalar sin perder los sonidos'
} finally { $env:APPDATA = $antes; Remove-ItemProperty $run 'Soundboard Prueba' -ErrorAction SilentlyContinue }
Copy-Item "$t\final\out\Instalar Soundboard.exe" $app -Force; Set-Content "$aqui\version.txt" $numero
# lo que mira la app para saber si hay versión nueva; se publica en GitHub después del instalador
[IO.File]::WriteAllText("$aqui\version.json", (@{ numero = $numero; sha256 = (Get-FileHash "$app\Instalar Soundboard.exe").Hash.ToLower() } | ConvertTo-Json))
$mb = [math]::Round((Get-Item "$app\Instalar Soundboard.exe").Length / 1MB, 1)
Write-Output "LISTO: versión $version, $mb MB, en $app\Instalar Soundboard.exe ($([math]::Round(((Get-Date) - $inicio).TotalSeconds)) segundos)"