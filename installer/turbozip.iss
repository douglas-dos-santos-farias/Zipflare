; Built by build-setup.ps1, which passes AppVersion, CliDir and GuiDir.

; Windows wants plain numbers: 1.0.0-rc.1 is 1.0.0 there.
#define Dash Pos("-", AppVersion)
#define NumericVersion Dash > 0 ? Copy(AppVersion, 1, Dash - 1) : AppVersion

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

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
; On its own folder: the PATH must not show the libraries of the window to other programs.
; First: if the command is running, giving up here leaves the installed version whole.
Source: "{#CliDir}\turbozip.exe"; DestDir: "{app}\bin"; Flags: ignoreversion
Source: "{#GuiDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{commonprograms}\TurboZip"; Filename: "{app}\turbozip-gui.exe"
Name: "{commondesktop}\TurboZip"; Filename: "{app}\turbozip-gui.exe"; Tasks: desktopicon

[Code]
#include "path.iss"

const
  EnvironmentKey = 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment';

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
  // Before Windows is told that the environment changed.
  if CurUninstallStep = usUninstall then
    UpdatePath(False);
end;
