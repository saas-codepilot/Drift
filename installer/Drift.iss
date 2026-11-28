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
SetupIconFile=..\src\Drift\Assets\Drift.ico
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
const
  SPI_SETSCREENSAVETIMEOUT = $000F;
  SPI_SETSCREENSAVEACTIVE = $0011;
  SPIF_UPDATEINIFILE_SENDCHANGE = $0003;
  DefaultScreenSaveTimeout = 300; { Drift's own default idle time, 5 minutes }
  DotNetDownloadUrl = 'https://dotnet.microsoft.com/download/dotnet/8.0';
  DesktopKey = 'Control Panel\Desktop';
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';

{ Tells Windows about a screen saver change now (and writes it), instead of at the next sign-in. }
function SystemParametersInfo(uiAction: Cardinal; uiParam: Integer; pvParam: Integer; fWinIni: Cardinal): Boolean;
  external 'SystemParametersInfoW@user32.dll stdcall';

{ ---- the .NET 8 Desktop Runtime ----
  Drift.exe and Drift.scr are framework-dependent: without the .NET 8 Desktop Runtime (x64) Windows would start the screen saver and
  nothing would play. The runtime is looked for where the program itself would look: DOTNET_ROOT_X64 / DOTNET_ROOT, the install location
  that the .NET installer registers, and the default Program Files folder. /DOTNETROOT=<folder> checks only that folder (support and the
  automated installer test). }

function HasFrameworkIn(Root, Name: String): Boolean;
var
  FindRec: TFindRec;
  Folder: String;
begin
  Result := False;
  if Root = '' then Exit;
  Folder := AddBackslash(Root) + 'shared\' + Name + '\';
  if FindFirst(Folder + '8.*', FindRec) then
  try
    repeat
      if ((FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0) and FileExists(Folder + FindRec.Name + '\' + Name + '.deps.json') then
      begin
        Result := True;
        Exit;
      end;
    until not FindNext(FindRec);
  finally
    FindClose(FindRec);
  end;
end;

function HasDesktopRuntime8In(Root: String): Boolean;
begin
  Result := HasFrameworkIn(Root, 'Microsoft.NETCore.App') and HasFrameworkIn(Root, 'Microsoft.WindowsDesktop.App');
  if Result then Log('.NET 8 Desktop Runtime found in ' + Root)
  else if Root <> '' then Log('.NET 8 Desktop Runtime not found in ' + Root);
end;

function DesktopRuntime8Installed(): Boolean;
var
  Root: String;
begin
  Root := ExpandConstant('{param:DOTNETROOT|}');
  if Root <> '' then
  begin
    Result := HasDesktopRuntime8In(Root);
    Exit;
  end;

  Result := HasDesktopRuntime8In(GetEnv('DOTNET_ROOT_X64')) or HasDesktopRuntime8In(GetEnv('DOTNET_ROOT'));
  if Result then Exit;
  if RegQueryStringValue(HKLM32, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64', 'InstallLocation', Root) and HasDesktopRuntime8In(Root) then
  begin
    Result := True;
    Exit;
  end;
  if IsWin64 then
    Result := HasDesktopRuntime8In(ExpandConstant('{commonpf64}\dotnet')) or HasDesktopRuntime8In(ExpandConstant('{commonpf64}\dotnet\x64'));
end;

function InitializeSetup(): Boolean;
var
  ErrorCode: Integer;
begin
  Result := DesktopRuntime8Installed();
  if Result then Exit;
  Log('Setup stops: the .NET 8 Desktop Runtime (x64) is not installed.');
  { Silent installs (/SUPPRESSMSGBOXES) take the default answer, No, and end with a non-zero exit code without installing anything. }
  if SuppressibleMsgBox('Drift needs the Microsoft .NET 8 Desktop Runtime (x64), which is not installed on this PC.' + #13#10#13#10 +
       'Nothing has been installed. Click Yes to open Microsoft''s download page: install ".NET Desktop Runtime 8" (x64) there, then run this setup again.',
       mbError, MB_YESNO, IDNO) = IDYES then
    ShellExecAsOriginalUser('open', DotNetDownloadUrl, '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
  Result := False;
end;

{ ---- screen saver ---- }

procedure CurStepChanged(CurStep: TSetupStep);
var
  Text: String;
  Timeout: Integer;
begin
  if (CurStep = ssPostInstall) and WizardIsTaskSelected('setscr') then
  begin
    { [Registry] has already pointed Windows at Drift.scr. Keep the user's idle time when there is one; then make Windows use it now. }
    if not RegQueryStringValue(HKCU, DesktopKey, 'ScreenSaveTimeOut', Text) then Text := '';
    Timeout := StrToIntDef(Trim(Text), 0);
    if Timeout <= 0 then Timeout := DefaultScreenSaveTimeout;
    if not SystemParametersInfo(SPI_SETSCREENSAVETIMEOUT, Timeout, 0, SPIF_UPDATEINIFILE_SENDCHANGE) then Log('Could not apply the screen saver idle time.');
    if not SystemParametersInfo(SPI_SETSCREENSAVEACTIVE, 1, 0, SPIF_UPDATEINIFILE_SENDCHANGE) then Log('Could not switch the screen saver on.');
  end;
end;

{ True when a command line starts a program from this installation's folder. }
function IsFromThisInstall(Command: String): Boolean;
begin
  Result := Pos(Lowercase(AddBackslash(ExpandConstant('{app}'))), Lowercase(Command)) > 0;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Current: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    { Only un-select the screen saver if Windows is currently set to ours, and tell Windows now. }
    if RegQueryStringValue(HKCU, DesktopKey, 'SCRNSAVE.EXE', Current) then
      if CompareText(ExtractFileName(Current), 'Drift.scr') = 0 then
      begin
        RegDeleteValue(HKCU, DesktopKey, 'SCRNSAVE.EXE');
        SystemParametersInfo(SPI_SETSCREENSAVEACTIVE, 0, 0, SPIF_UPDATEINIFILE_SENDCHANGE);
      end;

    { "Start with Windows" can also be switched on inside Drift, which this setup does not record: remove it when it starts this copy. }
    if RegQueryStringValue(HKCU, RunKey, 'Drift', Current) and IsFromThisInstall(Current) then
      RegDeleteValue(HKCU, RunKey, 'Drift');

    { Versions up to 0.6 copied the screen saver to %LocalAppData%\Drift from the settings window; only that one file is removed. }
    DeleteFile(ExpandConstant('{localappdata}\Drift\Drift.scr'));
  end;
end;
