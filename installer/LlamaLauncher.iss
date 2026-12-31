; Dibangun oleh build.ps1
#define AppName "Llama Launcher"
#define AppExe "LlamaLauncher.exe"
#ifndef AppVersion
  #define AppVersion "1.0.2"
#endif
#ifndef Suffix
  #define Suffix ""
#endif

[Setup]
AppId={{B5B0B0A4-6B0C-4B5E-9C0E-2F6A4D1E7C31}
AppName={#AppName}
AppVersion={#AppVersion}
AppMutex=LlamaLauncherSingleInstance
DefaultDirName={autopf}\LlamaLauncher
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\artifacts
OutputBaseFilename=LlamaLauncher-Setup-{#AppVersion}{#Suffix}
UninstallDisplayIcon={app}\{#AppExe}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\assets\LlamaLauncher.ico

[Tasks]
Name: autostart; Description: "Jalankan otomatis saat Windows menyala"
Name: desktopicon; Description: "Buat ikon di Desktop"

[InstallDelete]
; Sisa versi SelfContained akan mengganggu versi biasa bila dipasang menimpanya.
Type: files; Name: "{app}\hostfxr.dll"
Type: files; Name: "{app}\hostpolicy.dll"

[Files]
Source: "..\artifacts\publish{#Suffix}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "LlamaLauncher"; ValueData: """{app}\{#AppExe}"" --auto"; Tasks: autostart

[Run]
Filename: "{app}\{#AppExe}"; Description: "Buka {#AppName}"; Flags: nowait postinstall skipifsilent

[Code]
// Autostart juga bisa dinyalakan dari aplikasinya, jadi selalu dibersihkan di sini.
procedure CurUninstallStepChanged(Step: TUninstallStep);
begin
  if Step = usPostUninstall then
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'LlamaLauncher');
end;
