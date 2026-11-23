; Drift installer (Inno Setup 6). Per-user: no administrator rights, nothing is written outside the user's profile.
; Build: ISCC.exe /DMyAppVersion=0.6.0 installer\Drift.iss   (expects dist\Drift.exe from the single-file publish)
#ifndef MyAppVersion
  #define MyAppVersion "0.0.0"
#endif

[Setup]
AppId={{B0C1A6E4-5C73-4B53-9A3A-1F6D2E7A9C10}
AppName=Drift
AppVersion={#MyAppVersion}
AppVerName=Drift {#MyAppVersion}
AppPublisher=Drift
DefaultDirName={localappdata}\Programs\Drift
DefaultGroupName=Drift
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist-installer
OutputBaseFilename=Drift-Setup
SetupIconFile=..\src\MacAerialScreenSaver\Assets\Drift.ico
UninstallDisplayIcon={app}\Drift.exe
UninstallDisplayName=Drift
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
RestartApplications=no

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; Flags: unchecked
Name: "startup"; Description: "Start Drift in the tray when I sign in to Windows"; Flags: unchecked
Name: "setscr"; Description: "Use Drift as my Windows screen saver"; Flags: unchecked

[Files]
Source: "..\dist\Drift.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\dist\Drift.exe"; DestDir: "{app}"; DestName: "Drift.scr"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Drift"; Filename: "{app}\Drift.exe"; AppUserModelID: "Drift.App"; Comment: "Drift - Cinematic Worlds for Windows"
Name: "{autodesktop}\Drift"; Filename: "{app}\Drift.exe"; AppUserModelID: "Drift.App"; Tasks: desktopicon

[InstallDelete]
Type: files; Name: "{app}\AeroScape.exe"
Type: files; Name: "{app}\AeroScape.scr"
Type: files; Name: "{autoprograms}\AeroScape.lnk"
Type: files; Name: "{autodesktop}\AeroScape.lnk"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "AeroScape"; ValueType: none; Flags: deletevalue

Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Drift"; ValueData: """{app}\Drift.exe"" /tray"; Flags: uninsdeletevalue; Tasks: startup
Root: HKCU; Subkey: "Control Panel\Desktop"; ValueType: string; ValueName: "SCRNSAVE.EXE"; ValueData: "{app}\Drift.scr"; Tasks: setscr
Root: HKCU; Subkey: "Control Panel\Desktop"; ValueType: string; ValueName: "ScreenSaveActive"; ValueData: "1"; Tasks: setscr

[Run]
Filename: "{app}\Drift.exe"; Description: "Open Drift"; Flags: nowait postinstall skipifsilent

; Settings, downloaded videos and the log live in %AppData%\Drift and are deliberately NOT removed by the
; uninstaller or replaced by an upgrade.

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Current: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    { Only un-select the screen saver if Windows is currently set to ours. }
    if RegQueryStringValue(HKCU, 'Control Panel\Desktop', 'SCRNSAVE.EXE', Current) then
      if CompareText(ExtractFileName(Current), 'Drift.scr') = 0 then
        RegDeleteValue(HKCU, 'Control Panel\Desktop', 'SCRNSAVE.EXE');
  end;
end;
