; Dibangun oleh build.ps1
#define AppName "Llama Launcher"
#define AppExe "LlamaLauncher.exe"
#ifndef AppVersion
  #define AppVersion "1.0.4"
#endif
#ifndef Suffix
  #define Suffix ""
#endif

[Setup]
AppId={{B5B0B0A4-6B0C-4B5E-9C0E-2F6A4D1E7C31}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=Agnan Zakariya
AppPublisherURL=https://github.com/agnanzakariya/llama-launcher
VersionInfoVersion={#AppVersion}
VersionInfoCopyright=Copyright (c) 2026 Agnan Zakariya. MIT License.
LicenseFile=..\LICENSE
InfoBeforeFile=before-install.txt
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
#ifdef Sign
SignTool=signer
#endif

[Tasks]
Name: autostart; Description: "Start automatically with Windows"
Name: desktopicon; Description: "Create a desktop icon"

[InstallDelete]
; Sisa versi SelfContained akan mengganggu versi biasa bila dipasang menimpanya.
Type: files; Name: "{app}\hostfxr.dll"
Type: files; Name: "{app}\hostpolicy.dll"

[Files]
Source: "..\artifacts\publish{#Suffix}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "LlamaLauncher"; ValueData: """{app}\{#AppExe}"" --auto"; Tasks: autostart

[Run]
Filename: "{app}\{#AppExe}"; Description: "Open {#AppName}"; Flags: nowait postinstall skipifsilent
; Dipakai oleh fitur update di aplikasi.
Filename: "{app}\{#AppExe}"; Parameters: "--auto"; Flags: nowait; Check: Relaunch('auto')
Filename: "{app}\{#AppExe}"; Flags: nowait; Check: Relaunch('window')

[Code]
function Relaunch(Mode: String): Boolean;
begin
  Result := ExpandConstant('{param:relaunch|}') = Mode;
end;

// Autostart juga bisa dinyalakan dari aplikasinya, jadi selalu dibersihkan di sini.
procedure CurUninstallStepChanged(Step: TUninstallStep);
begin
  if Step = usPostUninstall then
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'LlamaLauncher');
end;
