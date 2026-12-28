#ifdef Prueba
  #define Nombre "Soundboard Prueba"
  #define Id "7D0C3B52-5C0E-4B7E-9B0B-3A1D5E2F9A99"
  #define Clase "SoundboardBandejaPrueba"
  #define Carpeta "trabajo\prueba"
  #define Datos "SoundboardPrueba"
#else
  #define Nombre "Soundboard"
  #define Id "B1E6A0C4-8F6E-4C36-A5F5-2D7C94E0D311"
  #define Clase "SoundboardBandeja"
  #define Carpeta "trabajo\final"
  #define Datos "Soundboard"
#endif
[Setup]
AppId={{{#Id}}
AppName={#Nombre}
AppVersion={#Version}
AppVerName={#Nombre}
UninstallDisplayName={#Nombre}
UninstallDisplayIcon={app}\Soundboard.exe
VersionInfoVersion={#Version}
DefaultDirName={autopf}\{#Nombre}
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
DisableProgramGroupPage=yes
DisableDirPage=auto
DisableReadyPage=yes
WizardStyle=modern dark
SetupIconFile={#Carpeta}\src\icono.ico
WizardSmallImageFile={#Carpeta}\src\icono.png
Compression=lzma2/max
SolidCompression=yes
CloseApplications=no
; Personal: con los sonidos y ajustes de este PC dentro, y en trozos que caben en la subida a Drive
#ifdef Personal
OutputDir={#Carpeta}\personal
DiskSpanning=yes
SlicesPerDisk=1
DiskSliceSize=6500000
#else
OutputDir={#Carpeta}\out
#endif
OutputBaseFilename=Instalar Soundboard
[Languages]
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"
[Tasks]
Name: "escritorio"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
[InstallDelete]
Type: filesandordirs; Name: "{app}\_internal"
[Files]
Source: "{#Carpeta}\dist\Soundboard\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion
Source: "{#Carpeta}\src\TUTORIAL.html"; DestDir: "{app}"; Flags: ignoreversion
#ifdef Personal
Source: "..\sonidos\*"; DestDir: "{userappdata}\{#Datos}\sonidos"; Flags: recursesubdirs onlyifdoesntexist uninsneveruninstall
Source: "..\config.json"; DestDir: "{userappdata}\{#Datos}"; Flags: onlyifdoesntexist uninsneveruninstall
#endif
[Icons]
Name: "{autoprograms}\{#Nombre}"; Filename: "{app}\Soundboard.exe"; AppUserModelID: "Soundboard.Memes.Discord"
Name: "{autodesktop}\{#Nombre}"; Filename: "{app}\Soundboard.exe"; AppUserModelID: "Soundboard.Memes.Discord"; Tasks: escritorio
[Registry]
; lo escribe la app si se elige abrirla con Windows; aquí solo se quita al desinstalar
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "{#Nombre}"; Flags: uninsdeletevalue
[Run]
Filename: "{app}\TUTORIAL.html"; Description: "Ver el tutorial completo"; Flags: postinstall shellexec nowait skipifsilent unchecked
Filename: "{app}\Soundboard.exe"; Description: "{cm:LaunchProgram,{#Nombre}}"; Flags: postinstall nowait skipifsilent
; cuando la app se actualiza sola, el instalador va sin preguntas y la vuelve a abrir
Filename: "{app}\Soundboard.exe"; Parameters: "--actualizada"; Flags: nowait; Check: Reabrir
[Code]
function Reabrir: Boolean;
begin
  Result := ExpandConstant('{param:REABRIR|0}') = '1';
end;
// La app sigue abierta junto al reloj: se le pide que se cierre para poder cambiar sus archivos
procedure CerrarApp;
var
  Ventana: HWND;
  I: Integer;
begin
  Ventana := FindWindowByClassName('{#Clase}');
  if Ventana <> 0 then begin
    PostMessage(Ventana, $8003, 0, 0);
    for I := 1 to 40 do begin
      Sleep(200);
      if FindWindowByClassName('{#Clase}') = 0 then break;
    end;
    Sleep(1000);
  end;
end;
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  CerrarApp;
  Result := '';
end;
function InitializeUninstall: Boolean;
begin
  Result := True;
end;
procedure CurUninstallStepChanged(Paso: TUninstallStep);
begin
  if Paso = usUninstall then CerrarApp;
end;
