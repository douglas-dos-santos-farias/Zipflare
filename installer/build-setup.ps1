<# Builds zipflare-<version>-win-x64-setup.exe from the published executables. #>
param(
    [Parameter(Mandatory)] [string] $Version,
    [Parameter(Mandatory)] [string] $Cli,
    [Parameter(Mandatory)] [string] $Gui,
    [Parameter(Mandatory)] [string] $Shell,
    [Parameter(Mandatory)] [string] $Out
)

$ErrorActionPreference = 'Stop'
$iscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 was not found. Install it with: winget install JRSoftware.InnoSetup' }

New-Item -ItemType Directory -Force $Out | Out-Null
& $iscc /Qp "/DAppVersion=$Version" "/DCliDir=$(Resolve-Path $Cli)" "/DGuiDir=$(Resolve-Path $Gui)" "/DShellDir=$(Resolve-Path $Shell)" "/O$(Resolve-Path $Out)" "$PSScriptRoot\zipflare.iss"
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed with code $LASTEXITCODE." }
