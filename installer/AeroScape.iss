; AeroScape installer (Inno Setup 6). Per-user: no administrator rights, nothing is written outside the user's profile.
; Build: ISCC.exe /DMyAppVersion=0.6.0 installer\AeroScape.iss   (expects dist\AeroScape.exe from the single-file publish)
#ifndef MyAppVersion
  #define MyAppVersion "0.0.0"
#endif

[Setup]
AppId={{B0C1A6E4-5C73-4B53-9A3A-1F6D2E7A9C10}
AppName=AeroScape
AppVersion={#MyAppVersion}
AppVerName=AeroScape {#MyAppVersion}
AppPublisher=AeroScape
DefaultDirName={localappdata}\Programs\AeroScape
DefaultGroupName=AeroScape
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist-installer
OutputBaseFilename=AeroScape-Setup
SetupIconFile=..\src\MacAerialScreenSaver\Assets\AeroScape.ico
UninstallDisplayIcon={app}\AeroScape.exe
UninstallDisplayName=AeroScape
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
RestartApplications=no

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; Flags: unchecked
Name: "startup"; Description: "Start AeroScape in the tray when I sign in to Windows"; Flags: unchecked
Name: "setscr"; Description: "Use AeroScape as my Windows screen saver"; Flags: unchecked

[Files]
Source: "..\dist\AeroScape.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\dist\AeroScape.exe"; DestDir: "{app}"; DestName: "AeroScape.scr"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\AeroScape"; Filename: "{app}\AeroScape.exe"; AppUserModelID: "AeroScape.App"; Comment: "AeroScape - Cinematic Worlds for Windows"
Name: "{autodesktop}\AeroScape"; Filename: "{app}\AeroScape.exe"; AppUserModelID: "AeroScape.App"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "AeroScape"; ValueData: """{app}\AeroScape.exe"" /tray"; Flags: uninsdeletevalue; Tasks: startup
Root: HKCU; Subkey: "Control Panel\Desktop"; ValueType: string; ValueName: "SCRNSAVE.EXE"; ValueData: "{app}\AeroScape.scr"; Tasks: setscr
Root: HKCU; Subkey: "Control Panel\Desktop"; ValueType: string; ValueName: "ScreenSaveActive"; ValueData: "1"; Tasks: setscr

[Run]
Filename: "{app}\AeroScape.exe"; Description: "Open AeroScape"; Flags: nowait postinstall skipifsilent

; Settings, downloaded videos and the log live in %AppData%\MacAerialScreenSaver and are deliberately NOT removed by the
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
      if CompareText(ExtractFileName(Current), 'AeroScape.scr') = 0 then
        RegDeleteValue(HKCU, 'Control Panel\Desktop', 'SCRNSAVE.EXE');
  end;
end;
