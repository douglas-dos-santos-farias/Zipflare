; Built by build-setup.ps1, which passes AppVersion, CliDir, GuiDir and ShellDir.

; Windows wants plain numbers: 1.0.0-rc.1 is 1.0.0 there.
#define Dash Pos("-", AppVersion)
#define NumericVersion Dash > 0 ? Copy(AppVersion, 1, Dash - 1) : AppVersion

#define MenuClass "{{B9C5E1A7-2F64-4D3B-8E0A-61D7C3F4A925}"
#define DefaultApps "ms-settings:defaultapps?registeredAppMachine=TurboZip"

[Setup]
; Never change it: it is how an upgrade finds what is installed.
AppId={{8E0B6C1D-4A57-4F0E-9C53-2B7D1A6F3E94}
AppName=TurboZip
AppVersion={#AppVersion}
AppPublisher=TurboZip
AppPublisherURL=https://github.com/douglas-dos-santos-farias/Turbozip
VersionInfoVersion={#NumericVersion}
OutputBaseFilename=turbozip-{#AppVersion}-win-x64-setup
DefaultDirName={autopf}\Turbozip
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
ChangesEnvironment=yes
ChangesAssociations=yes
; An open window or a running command may be in the middle of a compression: the user closes it, never Setup.
AppMutex=TurboZip.Gui
CloseApplications=no
ShowLanguageDialog=no
LicenseFile=..\LICENSE
SetupIconFile=..\src\Turbozip.Gui\Assets\turbozip.ico
UninstallDisplayIcon={app}\turbozip-gui.exe
WizardStyle=modern
SolidCompression=yes

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[CustomMessages]
en.ContextMenu=Add TurboZip to the context menu of files and folders
ptbr.ContextMenu=Adicionar o TurboZip ao menu de contexto de arquivos e pastas
en.MakeDefault=Choose TurboZip for .zip files (opens Settings)
ptbr.MakeDefault=Escolher o TurboZip para arquivos .zip (abre as Configurações)

[Tasks]
Name: "contextmenu"; Description: "{cm:ContextMenu}"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
; On its own folder: the PATH must not show the libraries of the window to other programs.
; First: if the command is running, giving up here leaves the installed version whole.
Source: "{#CliDir}\turbozip.exe"; DestDir: "{app}\bin"; Flags: ignoreversion
Source: "{#GuiDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs
Source: "{#ShellDir}\turbozip-shell.dll"; DestDir: "{app}"; Flags: ignoreversion; BeforeInstall: SetMenuAside
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion

[UninstallDelete]
Type: files; Name: "{app}\turbozip-shell.*.old"

[Registry]
; The context menu. An upgrade without the task takes it out.
Root: HKLM; Subkey: "Software\Classes\CLSID\{#MenuClass}"; ValueType: string; ValueData: "TurboZip"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKLM; Subkey: "Software\Classes\CLSID\{#MenuClass}\InprocServer32"; ValueType: string; ValueData: "{app}\turbozip-shell.dll"; Tasks: contextmenu
Root: HKLM; Subkey: "Software\Classes\CLSID\{#MenuClass}\InprocServer32"; ValueType: string; ValueName: "ThreadingModel"; ValueData: "Apartment"; Tasks: contextmenu
Root: HKLM; Subkey: "Software\Classes\*\shell\TurboZip"; ValueType: string; ValueName: "MUIVerb"; ValueData: "TurboZip"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKLM; Subkey: "Software\Classes\*\shell\TurboZip"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\turbozip-gui.exe,0"; Tasks: contextmenu
Root: HKLM; Subkey: "Software\Classes\*\shell\TurboZip"; ValueType: string; ValueName: "ExplorerCommandHandler"; ValueData: "{#MenuClass}"; Tasks: contextmenu
; Without it Windows hides the entry when more than 15 files are selected.
Root: HKLM; Subkey: "Software\Classes\*\shell\TurboZip"; ValueType: string; ValueName: "MultiSelectModel"; ValueData: "Player"; Tasks: contextmenu
Root: HKLM; Subkey: "Software\Classes\*\shell\TurboZip"; ValueType: none; Flags: deletekey; Tasks: not contextmenu
Root: HKLM; Subkey: "Software\Classes\Directory\shell\TurboZip"; ValueType: string; ValueName: "MUIVerb"; ValueData: "TurboZip"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKLM; Subkey: "Software\Classes\Directory\shell\TurboZip"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\turbozip-gui.exe,0"; Tasks: contextmenu
Root: HKLM; Subkey: "Software\Classes\Directory\shell\TurboZip"; ValueType: string; ValueName: "ExplorerCommandHandler"; ValueData: "{#MenuClass}"; Tasks: contextmenu
Root: HKLM; Subkey: "Software\Classes\Directory\shell\TurboZip"; ValueType: string; ValueName: "MultiSelectModel"; ValueData: "Player"; Tasks: contextmenu
Root: HKLM; Subkey: "Software\Classes\Directory\shell\TurboZip"; ValueType: none; Flags: deletekey; Tasks: not contextmenu
Root: HKLM; Subkey: "Software\Classes\CLSID\{#MenuClass}"; ValueType: none; Flags: deletekey; Tasks: not contextmenu

; What TurboZip offers to do with a .zip. What opens it now is left alone: Windows gives that choice to the user.
Root: HKLM; Subkey: "Software\Classes\TurboZip.zip"; ValueType: string; ValueData: "ZIP archive"; Flags: uninsdeletekey
Root: HKLM; Subkey: "Software\Classes\TurboZip.zip\DefaultIcon"; ValueType: string; ValueData: "{app}\turbozip-gui.exe,0"
Root: HKLM; Subkey: "Software\Classes\TurboZip.zip\shell\open\command"; ValueType: string; ValueData: """{app}\turbozip-gui.exe"" ""%1"""
Root: HKLM; Subkey: "Software\Classes\.zip\OpenWithProgids"; ValueType: string; ValueName: "TurboZip.zip"; ValueData: ""; Flags: uninsdeletevalue
Root: HKLM; Subkey: "Software\Turbozip"; Flags: uninsdeletekey
Root: HKLM; Subkey: "Software\Turbozip\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "TurboZip"
Root: HKLM; Subkey: "Software\Turbozip\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Compress and extract ZIP files"
Root: HKLM; Subkey: "Software\Turbozip\Capabilities\FileAssociations"; ValueType: string; ValueName: ".zip"; ValueData: "TurboZip.zip"
Root: HKLM; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "TurboZip"; ValueData: "Software\Turbozip\Capabilities"; Flags: uninsdeletevalue

[Run]
Filename: "{#DefaultApps}"; Description: "{cm:MakeDefault}"; Flags: postinstall unchecked shellexec nowait skipifsilent runasoriginaluser

[Icons]
Name: "{commonprograms}\TurboZip"; Filename: "{app}\turbozip-gui.exe"
Name: "{commondesktop}\TurboZip"; Filename: "{app}\turbozip-gui.exe"; Tasks: desktopicon

[Code]
#include "path.iss"

const
  EnvironmentKey = 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment';

function MoveFileEx(Source: String; Target: Cardinal; Flags: Cardinal): Boolean;
  external 'MoveFileExW@kernel32.dll stdcall';

// Explorer keeps the menu loaded: it cannot be replaced then, but it can be renamed. No restart is asked for.
procedure SetMenuAside;
var
  Menu, Old: String;
begin
  Menu := ExpandConstant('{app}\turbozip-shell.dll');
  DelTree(ExpandConstant('{app}\turbozip-shell.*.old'), False, True, False);
  if not FileExists(Menu) or DeleteFile(Menu) then
    Exit;
  Old := ExpandConstant('{app}\turbozip-shell.') + GetDateTimeString('yyyymmddhhnnss', #0, #0) + '.old';
  if RenameFile(Menu, Old) then
    MoveFileEx(Old, 0, 4 { when Windows restarts, delete });
end;

procedure UpdatePath(Add: Boolean);
var
  Before, After: String;
begin
  // Not read, not written: anything else could cost the user the whole PATH.
  if not RegQueryStringValue(HKLM, EnvironmentKey, 'Path', Before) then
  begin
    Log('The PATH could not be read and was left alone.');
    Exit;
  end;

  if Add then
    After := AddEntry(Before, ExpandConstant('{app}\bin'))
  else
    After := RemoveEntry(Before, ExpandConstant('{app}\bin'));

  if (After <> Before) and not RegWriteExpandStringValue(HKLM, EnvironmentKey, 'Path', After) then
    Log('The PATH could not be written.');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
    UpdatePath(True);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    SetMenuAside;
    // Before Windows is told that the environment changed.
    UpdatePath(False);
  end;
end;
