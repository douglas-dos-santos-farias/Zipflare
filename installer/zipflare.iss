; Built by build-setup.ps1, which passes AppVersion, CliDir, GuiDir and ShellDir.

; Windows wants plain numbers: 1.0.0-rc.1 is 1.0.0 there.
#define Dash Pos("-", AppVersion)
#define NumericVersion Dash > 0 ? Copy(AppVersion, 1, Dash - 1) : AppVersion

#define MenuClass "{{4A452DA6-8690-4FEE-9ED7-8563D92561EA}"
#define DefaultApps "ms-settings:defaultapps?registeredAppMachine=Zipflare"

[Setup]
; Never change it: it is how an upgrade finds what is installed.
AppId={{449C5DB2-E45E-4BF9-A23B-DA931B3560E9}
AppName=Zipflare
AppVersion={#AppVersion}
AppPublisher=Zipflare
AppPublisherURL=https://github.com/douglas-dos-santos-farias/Zipflare
VersionInfoVersion={#NumericVersion}
OutputBaseFilename=zipflare-{#AppVersion}-win-x64-setup
DefaultDirName={autopf}\Zipflare
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
ChangesEnvironment=yes
ChangesAssociations=yes
; An open window or a running command may be in the middle of a compression: the user closes it, never Setup.
AppMutex=Zipflare.Gui
CloseApplications=no
ShowLanguageDialog=no
LicenseFile=..\LICENSE
SetupIconFile=..\src\Zipflare.Gui\Assets\zipflare.ico
UninstallDisplayIcon={app}\zipflare-gui.exe
WizardStyle=modern
SolidCompression=yes

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[CustomMessages]
en.ContextMenu=Add Zipflare to the context menu of files and folders
ptbr.ContextMenu=Adicionar o Zipflare ao menu de contexto de arquivos e pastas
en.MakeDefault=Choose Zipflare for .zip files (opens Settings)
ptbr.MakeDefault=Escolher o Zipflare para arquivos .zip (abre as Configurações)

[Tasks]
Name: "contextmenu"; Description: "{cm:ContextMenu}"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
; On its own folder: the PATH must not show the libraries of the window to other programs.
; First: if the command is running, giving up here leaves the installed version whole.
Source: "{#CliDir}\zipflare.exe"; DestDir: "{app}\bin"; Flags: ignoreversion
Source: "{#GuiDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs
Source: "{#ShellDir}\zipflare-shell.dll"; DestDir: "{app}"; Flags: ignoreversion; BeforeInstall: SetMenuAside
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion

[UninstallDelete]
Type: files; Name: "{app}\zipflare-shell.*.old"

[Registry]
; The context menu. An upgrade without the task takes it out.
Root: HKLM; Subkey: "Software\Classes\CLSID\{#MenuClass}"; ValueType: string; ValueData: "Zipflare"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKLM; Subkey: "Software\Classes\CLSID\{#MenuClass}\InprocServer32"; ValueType: string; ValueData: "{app}\zipflare-shell.dll"; Tasks: contextmenu
Root: HKLM; Subkey: "Software\Classes\CLSID\{#MenuClass}\InprocServer32"; ValueType: string; ValueName: "ThreadingModel"; ValueData: "Apartment"; Tasks: contextmenu
Root: HKLM; Subkey: "Software\Classes\*\shell\Zipflare"; ValueType: string; ValueName: "MUIVerb"; ValueData: "Zipflare"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKLM; Subkey: "Software\Classes\*\shell\Zipflare"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\zipflare-gui.exe,0"; Tasks: contextmenu
Root: HKLM; Subkey: "Software\Classes\*\shell\Zipflare"; ValueType: string; ValueName: "ExplorerCommandHandler"; ValueData: "{#MenuClass}"; Tasks: contextmenu
; Without it Windows hides the entry when more than 15 files are selected.
Root: HKLM; Subkey: "Software\Classes\*\shell\Zipflare"; ValueType: string; ValueName: "MultiSelectModel"; ValueData: "Player"; Tasks: contextmenu
Root: HKLM; Subkey: "Software\Classes\*\shell\Zipflare"; ValueType: none; Flags: deletekey; Tasks: not contextmenu
Root: HKLM; Subkey: "Software\Classes\Directory\shell\Zipflare"; ValueType: string; ValueName: "MUIVerb"; ValueData: "Zipflare"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKLM; Subkey: "Software\Classes\Directory\shell\Zipflare"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\zipflare-gui.exe,0"; Tasks: contextmenu
Root: HKLM; Subkey: "Software\Classes\Directory\shell\Zipflare"; ValueType: string; ValueName: "ExplorerCommandHandler"; ValueData: "{#MenuClass}"; Tasks: contextmenu
Root: HKLM; Subkey: "Software\Classes\Directory\shell\Zipflare"; ValueType: string; ValueName: "MultiSelectModel"; ValueData: "Player"; Tasks: contextmenu
Root: HKLM; Subkey: "Software\Classes\Directory\shell\Zipflare"; ValueType: none; Flags: deletekey; Tasks: not contextmenu
Root: HKLM; Subkey: "Software\Classes\CLSID\{#MenuClass}"; ValueType: none; Flags: deletekey; Tasks: not contextmenu

; What Zipflare offers to do with a .zip. What opens it now is left alone: Windows gives that choice to the user.
Root: HKLM; Subkey: "Software\Classes\Zipflare.zip"; ValueType: string; ValueData: "ZIP archive"; Flags: uninsdeletekey
Root: HKLM; Subkey: "Software\Classes\Zipflare.zip\DefaultIcon"; ValueType: string; ValueData: "{app}\zipflare-gui.exe,0"
Root: HKLM; Subkey: "Software\Classes\Zipflare.zip\shell\open\command"; ValueType: string; ValueData: """{app}\zipflare-gui.exe"" ""%1"""
Root: HKLM; Subkey: "Software\Classes\.zip\OpenWithProgids"; ValueType: string; ValueName: "Zipflare.zip"; ValueData: ""; Flags: uninsdeletevalue
Root: HKLM; Subkey: "Software\Zipflare"; Flags: uninsdeletekey
Root: HKLM; Subkey: "Software\Zipflare\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "Zipflare"
Root: HKLM; Subkey: "Software\Zipflare\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Compress and extract ZIP files"
Root: HKLM; Subkey: "Software\Zipflare\Capabilities\FileAssociations"; ValueType: string; ValueName: ".zip"; ValueData: "Zipflare.zip"
Root: HKLM; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "Zipflare"; ValueData: "Software\Zipflare\Capabilities"; Flags: uninsdeletevalue

[Run]
Filename: "{#DefaultApps}"; Description: "{cm:MakeDefault}"; Flags: postinstall unchecked shellexec nowait skipifsilent runasoriginaluser

[Icons]
Name: "{commonprograms}\Zipflare"; Filename: "{app}\zipflare-gui.exe"
Name: "{commondesktop}\Zipflare"; Filename: "{app}\zipflare-gui.exe"; Tasks: desktopicon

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
  Menu := ExpandConstant('{app}\zipflare-shell.dll');
  DelTree(ExpandConstant('{app}\zipflare-shell.*.old'), False, True, False);
  if not FileExists(Menu) or DeleteFile(Menu) then
    Exit;
  Old := ExpandConstant('{app}\zipflare-shell.') + GetDateTimeString('yyyymmddhhnnss', #0, #0) + '.old';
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
