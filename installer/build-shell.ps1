<# Builds turbozip-shell.dll, the context menu. With -Test, also asks Windows for real menus made with it. #>
param(
    [Parameter(Mandatory)] [string] $Out,
    [switch] $Test
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$installer = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer"
$studio = if (Test-Path "$installer\vswhere.exe") {
    & "$installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
}
if (-not $studio) { throw 'The Visual C++ build tools were not found: see the README.' }

$Out = (New-Item -ItemType Directory -Force $Out).FullName
# vcvars64.bat looks for vswhere on the PATH.
$env:PATH += ";$installer"

function Invoke-Compiler([string] $folder, [string] $arguments) {
    $folder = (New-Item -ItemType Directory -Force $folder).FullName
    Push-Location $folder
    try {
        cmd /d /s /c "`"$studio\VC\Auxiliary\Build\vcvars64.bat`" >nul && cl /nologo /std:c++17 /O1 /W4 /WX /EHsc /MT /utf-8 /guard:cf /DUNICODE /D_UNICODE $arguments"
        if ($LASTEXITCODE -ne 0) { throw "The compiler failed with code $LASTEXITCODE." }
    }
    finally { Pop-Location }
}

$menu = "`"$root\src\Turbozip.Shell\menu.cpp`" /link /DLL /guard:cf /DEF:`"$root\src\Turbozip.Shell\turbozip-shell.def`""
Invoke-Compiler "$Out\obj" "/LD $menu /OUT:`"$Out\turbozip-shell.dll`""

if ($Test) {
    $bin = "$Out\test"
    $tests = "$root\tests\Turbozip.Shell.Tests"
    if (Test-Path $bin) { Remove-Item -Recurse -Force $bin }
    Invoke-Compiler $bin "/LD /DTURBOZIP_TEST $menu /OUT:turbozip-shell.dll"
    Invoke-Compiler $bin "/D_CRT_SECURE_NO_WARNINGS `"$tests\recorder.cpp`" /Fe:turbozip-gui.exe"
    Invoke-Compiler $bin "/D_CRT_SECURE_NO_WARNINGS `"$tests\menu-tests.cpp`" /Fe:menu-tests.exe /link shell32.lib shlwapi.lib ole32.lib user32.lib advapi32.lib"

    # For an administrator, Windows only takes the class of a menu from the registry of the machine.
    $class = $null
    if (([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        if (-not $env:CI) { throw 'Run the tests without administrator rights: with them, they would have to change the registry of this machine.' }
        $class = 'HKLM:\SOFTWARE\Classes\CLSID\{B9C5E1A7-2F64-4D3B-8E0A-61D7C3F4A925}'
        New-Item -Force "$class\InprocServer32" -Value "$bin\turbozip-shell.dll" | Out-Null
        Set-ItemProperty "$class\InprocServer32" ThreadingModel Apartment
    }
    try { & "$bin\menu-tests.exe" "$bin\data" }
    finally { if ($class) { Remove-Item -Recurse $class } }
    if ($LASTEXITCODE -ne 0) { throw "$LASTEXITCODE context menu tests failed." }
}
