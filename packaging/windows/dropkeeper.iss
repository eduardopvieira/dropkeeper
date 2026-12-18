; Dropkeeper installer for Windows (Inno Setup 6).
; Per-user install: no administrator rights, files in %LOCALAPPDATA%\Programs\Dropkeeper.
; Built by the release workflow; locally, from the repository root:
;   iscc /DAppVersion=0.1.0 /DSourceExe=publish\win-x64\Dropkeeper.App.exe /Odist packaging\windows\dropkeeper.iss

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceExe
  #define SourceExe "..\..\publish\win-x64\Dropkeeper.App.exe"
#endif

[Setup]
; Never change AppId: Windows uses it to find the installed copy on upgrade and uninstall.
AppId={{6D3F1A52-8C47-4E0B-9B2E-5A7C1D9E4F30}
AppName=Dropkeeper
AppVersion={#AppVersion}
AppVerName=Dropkeeper {#AppVersion}
AppPublisher=Dropkeeper
AppPublisherURL=https://github.com/eduardopvieira/dropkeeper
AppSupportURL=https://github.com/eduardopvieira/dropkeeper/issues
DefaultDirName={localappdata}\Programs\Dropkeeper
DisableDirPage=yes
DefaultGroupName=Dropkeeper
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
SetupIconFile=..\..\src\Dropkeeper.App\Assets\app.ico
UninstallDisplayIcon={app}\Dropkeeper.exe
UninstallDisplayName=Dropkeeper
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
OutputBaseFilename=Dropkeeper-{#AppVersion}-setup-win-x64
ShowLanguageDialog=auto
; Windows caches icons by file path: without this, an upgrade can keep showing the icon of an older build
; (it tells Explorer to rebuild its icon list at the end of setup).
ChangesAssociations=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[CustomMessages]
english.StartWithWindows=Start Dropkeeper when I sign in to Windows
brazilianportuguese.StartWithWindows=Abrir o Dropkeeper quando eu entrar no Windows
english.RemoveData=Also delete Dropkeeper's settings and saved login from this computer?%n%nTo revoke the login on Steam's side too, remove the device in Steam Mobile > Authorized devices.
brazilianportuguese.RemoveData=Apagar também as configurações e o login salvo do Dropkeeper neste computador?%n%nPara revogar o login também na Steam, remova o dispositivo em Steam Mobile > Dispositivos autorizados.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "startup"; Description: "{cm:StartWithWindows}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; DestName: "Dropkeeper.exe"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Dropkeeper"; Filename: "{app}\Dropkeeper.exe"
Name: "{autodesktop}\Dropkeeper"; Filename: "{app}\Dropkeeper.exe"; Tasks: desktopicon
Name: "{userstartup}\Dropkeeper"; Filename: "{app}\Dropkeeper.exe"; Tasks: startup

[Run]
; Also drop the per-user icon cache, so shortcuts show the current icon right away.
Filename: "{sys}\ie4uinit.exe"; Parameters: "-show"; Flags: runhidden skipifdoesntexist
Filename: "{app}\Dropkeeper.exe"; Description: "{cm:LaunchProgram,Dropkeeper}"; Flags: nowait postinstall skipifsilent
; The app's own update runs this installer with /SILENT /RELAUNCH: open Dropkeeper again afterwards.
Filename: "{app}\Dropkeeper.exe"; Flags: nowait; Check: Relaunch

[InstallDelete]
; Left by manual installs from before the installer existed.
Type: files; Name: "{app}\Dropkeeper.ico"
Type: files; Name: "{app}\Dropkeeper.old.exe"

[UninstallDelete]
; Left by manual installs from before the installer existed.
Type: files; Name: "{app}\Dropkeeper.ico"
Type: files; Name: "{app}\Dropkeeper.old.exe"

[Code]
function Relaunch(): Boolean;
begin
  Result := WizardSilent and (Pos('/RELAUNCH', Uppercase(GetCmdTail)) > 0);
end;

// Dropkeeper hides in the tray when its window closes, so it is still running during an
// upgrade or uninstall: stop it first, or its exe could not be replaced or removed.
procedure StopDropkeeper();
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM Dropkeeper.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopDropkeeper();
  Result := '';
end;

// A first install in Portuguese starts the app in Portuguese too (English is its default).
// An existing settings file is never touched: the language chosen in the app wins.
procedure CurStepChanged(CurStep: TSetupStep);
var
  Dir: String;
begin
  if (CurStep = ssPostInstall) and (ActiveLanguage = 'brazilianportuguese') then
  begin
    Dir := ExpandConstant('{userappdata}\Dropkeeper');
    if not FileExists(Dir + '\settings.json') then
    begin
      ForceDirectories(Dir);
      SaveStringToFile(Dir + '\settings.json', '{ "Language": "pt-BR" }', False);
    end;
  end;
end;

function InitializeUninstall(): Boolean;
begin
  StopDropkeeper();
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and not UninstallSilent then
    if MsgBox(CustomMessage('RemoveData'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      DelTree(ExpandConstant('{userappdata}\Dropkeeper'), True, True, True);
end;
