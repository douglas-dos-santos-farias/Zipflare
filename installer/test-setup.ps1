<#
Installs, upgrades and removes TurboZip for real, and checks what is left each time.
It changes the PATH of the machine (and puts it back at the end): meant for CI.
#>
param(
    [Parameter(Mandatory)] [string] $Setup,
    [Parameter(Mandatory)] [string] $Version,
    [switch] $Force
)

$ErrorActionPreference = 'Stop'
if (-not $env:CI -and -not $Force) { throw 'This installs TurboZip and changes the PATH of this machine. Use -Force to run it outside CI.' }

$app = "$env:ProgramFiles\Turbozip"
$bin = "$app\bin"
$gui = "$app\turbozip-gui.exe"
$shortcuts = @(
    "$([Environment]::GetFolderPath('CommonDesktopDirectory'))\TurboZip.lnk"
    "$([Environment]::GetFolderPath('CommonPrograms'))\TurboZip.lnk")
$uninstallKeys = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall'
$environment = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Control\Session Manager\Environment', $true)

function Assert([bool] $condition, [string] $what) {
    if (-not $condition) { throw "FAILED: $what" }
    Write-Host "ok: $what"
}

# Raw: the text as stored, with its %variables%.
function Get-RawPath { $environment.GetValue('Path', $null, 'DoNotExpandEnvironmentNames') }
function Set-RawPath([string] $value) { $environment.SetValue('Path', $value, 'ExpandString') }
function Assert-Path([string] $expected, [string] $what) {
    $actual = Get-RawPath
    if ($actual -cne $expected) { Write-Host "expected: $expected`nactual:   $actual" }
    Assert ($actual -ceq $expected) $what
    Assert ($environment.GetValueKind('Path') -eq 'ExpandString') "$what (kept as REG_EXPAND_SZ)"
}

function Get-Registrations { @(Get-ChildItem $uninstallKeys -ErrorAction SilentlyContinue | Where-Object { $_.GetValue('DisplayName') -like 'TurboZip*' }) }

# Waits for the child processes too: the uninstaller works from a copy of itself.
function Invoke-Silent([string] $file) {
    (Start-Process $file '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait -PassThru).ExitCode
}
function Install { Invoke-Silent (Resolve-Path $Setup).Path }
function Uninstall { Invoke-Silent "$app\unins000.exe" }

Assert (-not (Test-Path $app)) 'TurboZip is not installed yet'
$original = Get-RawPath
$originalKind = $environment.GetValueKind('Path')
$window = $command = $null
try {
    $before = $original.TrimEnd(';') + ';%SystemRoot%\TurbozipTest;'
    Set-RawPath $before
    Assert ((Install) -eq 0) 'installs'
    Assert-Path "$before$bin;" 'the PATH gained one entry'

    $env:PATH = [Environment]::ExpandEnvironmentVariables((Get-RawPath))
    Assert ((Get-Command turbozip).Source -eq "$bin\turbozip.exe") 'turbozip is found through the PATH'
    Assert ("$(turbozip --version)".StartsWith($Version)) "turbozip --version says $Version"

    $shell = New-Object -ComObject WScript.Shell
    foreach ($shortcut in $shortcuts) {
        Assert (Test-Path $shortcut) "$shortcut exists"
        Assert ($shell.CreateShortcut($shortcut).TargetPath -eq $gui) "$shortcut opens the window"
    }

    $window = Start-Process $gui -PassThru
    Start-Sleep -Seconds 5
    Assert (-not $window.HasExited) 'the installed window opens and stays open'
    Assert ((Install) -ne 0) 'an upgrade is refused while the window is open'
    Assert (-not $window.HasExited) 'the refused upgrade left the window alone'
    Stop-Process -Id $window.Id
    $window.WaitForExit()

    # Encrypting with the password still to come: it waits for as long as its input stays open.
    $start = [Diagnostics.ProcessStartInfo]::new("$bin\turbozip.exe", "compress `"$env:WINDIR\win.ini`" -o `"$env:TEMP\turbozip-test.zip`" --encrypt --password-stdin")
    $start.UseShellExecute = $false
    $start.RedirectStandardInput = $true
    $command = [Diagnostics.Process]::Start($start)
    Start-Sleep -Seconds 1
    Assert (-not $command.HasExited) 'the command is running'
    Assert ((Install) -ne 0) 'an upgrade is refused while the command is running'
    Assert (-not $command.HasExited) 'the refused upgrade left the command alone'
    $command.Kill()
    $command.WaitForExit()

    $other = $before + 'c:\program files\turbozip\BIN\;'
    Set-RawPath $other
    Assert ((Install) -eq 0) 'installs over itself'
    Assert-Path $other 'an entry written another way is not repeated'
    Assert ((Get-Registrations).Count -eq 1) 'there is a single installation'

    Assert ((Uninstall) -eq 0) 'uninstalls'
    Assert-Path $before 'the PATH is what it was'
    Assert (-not (Test-Path $app)) 'the folder is gone'
    foreach ($shortcut in $shortcuts) { Assert (-not (Test-Path $shortcut)) "$shortcut is gone" }
    Assert ((Get-Registrations).Count -eq 0) 'the registration is gone'

    $before = $before.TrimEnd(';')
    Set-RawPath $before
    Assert ((Install) -eq 0) 'installs again'
    Assert-Path "$before;$bin" 'the PATH gained one entry, without a trailing separator'
    Assert ((Uninstall) -eq 0) 'uninstalls again'
    Assert-Path $before 'the PATH is what it was, without a trailing separator'
}
finally {
    foreach ($process in $window, $command) { if ($process -and -not $process.HasExited) { $process.Kill() } }
    $environment.SetValue('Path', $original, $originalKind)
}
