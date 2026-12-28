# Publica en GitHub el instalador ya creado. notas: archivo con el texto de la publicación.
param([Parameter(Mandatory)][string]$Notas)
$ErrorActionPreference = 'Stop'; $repo = 'Jmcanogar/app-claude'; $aqui = $PSScriptRoot; $app = Split-Path $aqui
$v = Get-Content "$aqui\version.json" -Raw | ConvertFrom-Json
if ((Get-FileHash "$app\Instalar Soundboard.exe").Hash -ne $v.sha256) { throw 'El instalador no es el de version.json' }
function Comprueba($que) { if ($LASTEXITCODE) { throw "Ha fallado: $que" } }
# se sube con otro nombre y luego se cambia: así el archivo falta un segundo, no lo que tarda en subir
$sube = Join-Path $env:TEMP 'soundboard-subir'; New-Item -ItemType Directory -Force $sube | Out-Null
Copy-Item "$app\Instalar Soundboard.exe" "$sube\nuevo.exe" -Force; Copy-Item "$aqui\version.json" "$sube\nuevo.json" -Force
gh release upload soundboard "$sube\nuevo.exe" "$sube\nuevo.json" -R $repo --clobber; Comprueba 'subir'
$todo = (gh api "repos/$repo/releases/tags/soundboard" | ConvertFrom-Json).assets; Comprueba 'leer la publicación'
foreach ($par in @('nuevo.exe', 'Instalar-Soundboard.exe'), @('nuevo.json', 'version.json')) {
  $nuevo = $todo | Where-Object name -eq $par[0]; $viejo = $todo | Where-Object name -eq $par[1]
  if (-not $nuevo) { throw "No se ha subido $($par[0])" }
  if ($viejo) { gh api -X DELETE "repos/$repo/releases/assets/$($viejo.id)"; Comprueba 'quitar el anterior' }
  gh api -X PATCH "repos/$repo/releases/assets/$($nuevo.id)" -f "name=$($par[1])" -q .name; Comprueba 'cambiar el nombre'
}
gh release edit soundboard -R $repo --title "Soundboard 1.$($v.numero)" --notes-file $Notas; Comprueba 'las notas'
