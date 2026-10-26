; Inno Setup script. Built by build.ps1 from the release staging folder:
;   ISCC.exe /DAppVersion=1.0.0 /DStageDir=..\out\stage installer\GdpiTray.iss

#define AppName "GoodbyeDPI Tray"
#define AppExe "GdpiTray.exe"
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef StageDir
  #define StageDir "..\out\stage"
#endif

[Setup]
AppId={{8F3C2A6E-5B1D-4E7A-9C2F-3D6B1A4E8C21}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=MrHakan
AppPublisherURL=https://github.com/MrHakan/gdpi-tray
AppSupportURL=https://github.com/MrHakan/gdpi-tray/issues
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\out
OutputBaseFilename=GoodbyeDPI-Tray-{#AppVersion}-setup
SetupIconFile=..\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
; The app is closed in PrepareToInstall instead (it ignores WM_CLOSE and hides to the tray).
CloseApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#StageDir}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#StageDir}\{#AppExe}.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#StageDir}\engine\goodbyedpi.exe"; DestDir: "{app}\engine"; Flags: ignoreversion
; The driver may still be loaded right after the app is closed.
Source: "{#StageDir}\engine\WinDivert.dll"; DestDir: "{app}\engine"; Flags: uninsrestartdelete
Source: "{#StageDir}\engine\WinDivert64.sys"; DestDir: "{app}\engine"; Flags: uninsrestartdelete
; User-editable list: keep edits across upgrades.
Source: "{#StageDir}\engine\hosts.txt"; DestDir: "{app}\engine"; Flags: onlyifdoesntexist
Source: "{#StageDir}\licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "{#StageDir}\LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
; Started elevated by the installer, so it registers its no-UAC launch task right away.
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#AppExe}"; Flags: runhidden; RunOnceId: "StopApp"
Filename: "{app}\{#AppExe}"; Parameters: "--cleanup"; Flags: runhidden waituntilterminated; RunOnceId: "RemoveTasks"

[UninstallDelete]
Type: files; Name: "{app}\settings.ini"
Type: files; Name: "{app}\log.txt"

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  // Stopping the app also stops goodbyedpi.exe (it runs in the app's kill-on-close job).
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#AppExe}', '', SW_HIDE, ewWaitUntilTerminated, Code);
  if Code = 0 then
    Sleep(1500);
  Result := '';
end;
