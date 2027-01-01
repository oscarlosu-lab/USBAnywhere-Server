; USBAnywhere Server Installer Script
; Inno Setup 6
; (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server

#define MyAppName "USBAnywhere Server"
#ifndef MyAppVersion
#define MyAppVersion "4.0.1"
#endif
#define MyAppPublisher "oscarlosu-lab"
#define MyAppURL "https://github.com/oscarlosu-lab/USBAnywhere-Server"
#define MyAppExeName "USBAnywhere-Server.exe"
#ifndef SourceDir
#define SourceDir "Portable"
#endif

[Setup]
AppId={{6A1F8C3D-9B42-4E7A-8C5F-2D9E1A4B7C83}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
LicenseFile={#SourceDir}\LICENSE
OutputDir=..\
OutputBaseFilename=USBAnywhere-Server_Setup_v{#MyAppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=force
CloseApplicationsFilter=*.exe,*.dll
SetupIconFile={#SourceDir}\..\icon.ico

[Languages]
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
spanish.StartupTask=Iniciar con Windows
spanish.AdditionalOptionsGroup=Opciones adicionales:
spanish.RetireSnakeGroup=Cambio de SnakeUSBIP a USBAnywhere:
spanish.RetireSnakeTask=Desinstalar SnakeUSBIP Server, que ya no recibe versiones nuevas (tus ajustes se conservan)
spanish.RetiringSnake=Retirando SnakeUSBIP...
english.RetireSnakeGroup=Moving from SnakeUSBIP to USBAnywhere:
english.RetireSnakeTask=Uninstall SnakeUSBIP Server, which gets no new versions (your settings are kept)
english.RetiringSnake=Removing SnakeUSBIP...
english.StartupTask=Start with Windows
english.AdditionalOptionsGroup=Additional options:

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "startupicon"; Description: "{cm:StartupTask}"; GroupDescription: "{cm:AdditionalOptionsGroup}"; Flags: unchecked
Name: "retiresnake"; Description: "{cm:RetireSnakeTask}"; GroupDescription: "{cm:RetireSnakeGroup}"; Check: ShouldOfferSnakeRemoval

[Files]
; Main application
Source: "{#SourceDir}\USBAnywhere-Server.exe"; DestDir: "{app}"; Flags: ignoreversion

; Bundled USB ID database (offline vendor/product resolution)
Source: "{#SourceDir}\usb.ids"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist
Source: "{#SourceDir}\usb.ids.extra"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist

; Bundled signed VBoxUSB kernel drivers
Source: "{#SourceDir}\drivers\*"; DestDir: "{app}\drivers"; Flags: ignoreversion recursesubdirs createallsubdirs skipifsourcedoesntexist

; Documentation
Source: "{#SourceDir}\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\CHANGELOG.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon
; Keep the desktop shortcut for people who had one for SnakeUSBIP (its uninstaller removes the old one)
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: retiresnake and not desktopicon; Check: SnakeHasDesktopIcon

[Registry]
; Start with Windows (if selected)
Root: HKCU; Subkey: "SOFTWARE\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#MyAppName}"; ValueData: """{app}\{#MyAppExeName}"" --minimized"; Flags: uninsdeletevalue; Tasks: startupicon

[Run]
; Update signed kernel drivers only when missing, legacy, or hash-mismatched
Filename: "{app}\{#MyAppExeName}"; Parameters: "--ensure-vbox-drivers"; Flags: runhidden waituntilterminated
; Launch after install
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent runascurrentuser

[UninstallRun]
; Remove scheduled startup task and firewall rules on uninstall
Filename: "{sys}\schtasks.exe"; Parameters: "/delete /tn ""USBAnywhere Server"" /f"; Flags: runhidden; RunOnceId: "DelStartupTask"
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""USBAnywhere Server (TCP 3240)"""; Flags: runhidden; RunOnceId: "DelFwTcp"
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""USBAnywhere Discovery (UDP 3241)"""; Flags: runhidden; RunOnceId: "DelFwUdp"

[UninstallDelete]
; Clean up settings and logs on uninstall
Type: filesandordirs; Name: "{app}\logs"
Type: filesandordirs; Name: "{app}\data"
Type: files; Name: "{app}\settings.json"
Type: filesandordirs; Name: "{userappdata}\USBAnywhere-Server\logs"

[Code]
{ Only for machine-wide keys: every release has installed there, and any program of the user can write in HKCU,
  so a folder read from it must not decide which file this elevated setup deletes. }
procedure CleanupLegacyServerKey(RootKey: Integer);
var
  LegacyKey, DisplayName, OldDir, OldExe, CurDir: String;
  ResultCode: Integer;
begin
  LegacyKey := 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{B2C3D4E5-F6A7-8901-BCDE-F12345678901}_is1';
  if RegQueryStringValue(RootKey, LegacyKey, 'DisplayName', DisplayName) then
  begin
    if CompareText(Trim(DisplayName), 'USBAnywhere Server') = 0 then
    begin
      if RegQueryStringValue(RootKey, LegacyKey, 'InstallLocation', OldDir) then
      begin
        OldDir := RemoveBackslashUnlessRoot(Trim(OldDir));
        CurDir := RemoveBackslashUnlessRoot(ExpandConstant('{app}'));
        if (OldDir <> '') and (CompareText(OldDir, CurDir) <> 0) then
        begin
          OldExe := AddBackslash(OldDir) + 'USBAnywhere-Server.exe';
          if FileExists(OldExe) then
          begin
            Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM USBAnywhere-Server.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
            DeleteFile(OldExe);
          end;
        end;
      end;
      RegDeleteKeyIncludingSubkeys(RootKey, LegacyKey);
    end;
  end;
end;

{ SnakeUSBIP continues as USBAnywhere. Finds its uninstaller, whichever machine-wide registry view it used.
  HKCU is left out on purpose: this setup runs elevated and any program of the user can write there. }
function FindSnakeUninstaller(var RootKey: Integer; var Uninstaller: String): Boolean;
var
  Roots: array[0..1] of Integer;
  DisplayName: String;
  I: Integer;
begin
  Result := False;
  Roots[0] := HKLM64;
  Roots[1] := HKLM32;
  for I := 0 to 1 do
  begin
    if RegQueryStringValue(Roots[I], 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{B2C3D4E5-F6A7-8901-BCDE-F12345678901}_is1', 'DisplayName', DisplayName) and
       (Pos('snakeusbip', Lowercase(DisplayName)) = 1) and
       RegQueryStringValue(Roots[I], 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{B2C3D4E5-F6A7-8901-BCDE-F12345678901}_is1', 'UninstallString', Uninstaller) then
    begin
      Uninstaller := RemoveQuotes(Trim(Uninstaller));
      if FileExists(Uninstaller) then
      begin
        RootKey := Roots[I];
        Result := True;
        Exit;
      end;
    end;
  end;
end;

{ Silent installs cannot show the choice, so they never remove another program. }
function ShouldOfferSnakeRemoval: Boolean;
var
  RootKey: Integer;
  Uninstaller: String;
begin
  Result := (not WizardSilent) and FindSnakeUninstaller(RootKey, Uninstaller);
end;

function SnakeHasDesktopIcon: Boolean;
begin
  Result := FileExists(ExpandConstant('{autodesktop}\SnakeUSBIP Server.lnk'));
end;

{ Runs once USBAnywhere is already in place, so a failed install never leaves the PC without either program. }
procedure RetireSnakeUSBIP;
var
  RootKey, ResultCode, I: Integer;
  Uninstaller: String;
begin
  if not FindSnakeUninstaller(RootKey, Uninstaller) then
    Exit;
  WizardForm.StatusLabel.Caption := CustomMessage('RetiringSnake');
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM SnakeUSBIP-Server.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  { Settings, firewall rules and startup choice move over first: the uninstaller deletes the last two. }
  Exec(ExpandConstant('{app}\{#MyAppExeName}'), '--adopt-snakeusbip', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Log('Adopt SnakeUSBIP Server: ' + IntToStr(ResultCode));

  if not Exec(Uninstaller, '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
  begin
    Log('SnakeUSBIP uninstaller could not be started: ' + SysErrorMessage(ResultCode));
    Exit;
  end;
  { The uninstaller works from a temporary copy: its registry key goes away when it has finished. }
  for I := 1 to 120 do
  begin
    if not RegKeyExists(RootKey, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{B2C3D4E5-F6A7-8901-BCDE-F12345678901}_is1') then
      Break;
    Sleep(500);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  RunVal: String;
begin
  if CurStep = ssPostInstall then
  begin
    CleanupLegacyServerKey(HKLM64);
    CleanupLegacyServerKey(HKLM32);
    if RegQueryStringValue(HKCU, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Run', '{#MyAppName}', RunVal) then
      RegWriteStringValue(HKCU, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Run', '{#MyAppName}', '"' + ExpandConstant('{app}\{#MyAppExeName}') + '" --minimized');
    if WizardIsTaskSelected('retiresnake') then
      RetireSnakeUSBIP;
  end;
end;

{ Closes the server before its files are removed. A normal close first, so it releases its devices and ports. }
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ResultCode, I: Integer;
begin
  if (CurUninstallStep <> usUninstall) or not CheckForMutexes('Global\USBAnywhere_Server_SingleInstance_Mutex') then
    Exit;
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM {#MyAppExeName}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  for I := 1 to 20 do
  begin
    if not CheckForMutexes('Global\USBAnywhere_Server_SingleInstance_Mutex') then
      Break;
    Sleep(250);
  end;
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#MyAppExeName}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(500);
end;
