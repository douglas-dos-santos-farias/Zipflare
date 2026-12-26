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

$classes = 'HKLM:\SOFTWARE\Classes'
$menuClass = "$classes\CLSID\{B9C5E1A7-2F64-4D3B-8E0A-61D7C3F4A925}"
$ours = $menuClass, "$classes\*\shell\TurboZip", "$classes\Directory\shell\TurboZip", "$classes\TurboZip.zip", 'HKLM:\SOFTWARE\Turbozip'

# -LiteralPath: one of the keys is called "*".
function Get-Value([string] $key, [string] $name = '') {
    $item = Get-Item -LiteralPath $key -ErrorAction SilentlyContinue
    if ($item) { $item.GetValue($name) }
}

# In a process of its own, which lists the real menus and then stays, keeping the DLL loaded as Explorer would.
function Start-Menus([string] $folder) {
    $script = @'
$ErrorActionPreference = 'Stop'
# The menu itself: Shell.Application gives no name to an entry with a submenu.
Add-Type @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

[ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IShellItem {
    [return: MarshalAs(UnmanagedType.Interface)]
    object BindToHandler(IntPtr context, [In] ref Guid handler, [In] ref Guid type);
}

[ComImport, Guid("000214e4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IContextMenu {
    [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint first, uint last, uint flags);
}

public static class Menus {
    [DllImport("shell32", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, IntPtr context, [In] ref Guid type, out IShellItem item);
    [DllImport("user32")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32")] static extern int GetMenuItemCount(IntPtr menu);
    [DllImport("user32", CharSet = CharSet.Unicode)]
    static extern int GetMenuString(IntPtr menu, uint item, StringBuilder text, int size, uint flags);

    static readonly List<object> alive = new List<object>();

    public static string[] Of(string path) {
        Guid itemType = typeof(IShellItem).GUID, menuType = typeof(IContextMenu).GUID;
        Guid handler = new Guid("3981e225-f559-11d3-8e3a-00c04f6837d5");
        IShellItem item;
        SHCreateItemFromParsingName(path, IntPtr.Zero, ref itemType, out item);
        var context = (IContextMenu)item.BindToHandler(IntPtr.Zero, ref handler, ref menuType);
        alive.Add(context);
        IntPtr menu = CreatePopupMenu();
        Marshal.ThrowExceptionForHR(context.QueryContextMenu(menu, 0, 1, 0x7fff, 0));
        var names = new List<string>();
        for (uint i = 0; i < GetMenuItemCount(menu); i++) {
            var text = new StringBuilder(256);
            GetMenuString(menu, i, text, 256, 0x400);
            names.Add(text.ToString());
        }
        return names.ToArray();
    }
}
"@
$lines = @(foreach ($name in 'a.txt', 'folder', 'a.zip') {
    "$name=$([Menus]::Of("$env:MENU_FOLDER\$name") -contains 'TurboZip')"
})
$lines += "loaded=$([bool]((Get-Process -Id $PID).Modules | Where-Object ModuleName -eq 'turbozip-shell.dll'))"
$lines | Set-Content "$env:MENU_FOLDER\menus.tmp"
Move-Item "$env:MENU_FOLDER\menus.tmp" "$env:MENU_FOLDER\menus.txt"
Start-Sleep -Seconds 600
'@
    $env:MENU_FOLDER = $folder
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($script))
    $process = Start-Process powershell '-NoProfile', '-STA', '-EncodedCommand', $encoded -RedirectStandardError "$folder\errors.txt" -PassThru
    for ($i = 0; $i -lt 60 -and -not $process.HasExited -and -not (Test-Path "$folder\menus.txt"); $i++) { Start-Sleep -Milliseconds 500 }
    if (-not (Test-Path "$folder\menus.txt")) {
        Get-Content "$folder\errors.txt" | Write-Host
        if (-not $process.HasExited) { $process.Kill() }
        throw 'FAILED: the context menus could not be read'
    }
    $process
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
$zipBefore = Get-Value "$classes\.zip"
$window = $command = $menus = $null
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

    Assert ((Get-Value "$classes\TurboZip.zip\shell\open\command") -eq "`"$gui`" `"%1`"") 'a .zip can be opened with TurboZip'
    Assert ((Get-Item "$classes\.zip\OpenWithProgids").GetValueNames() -contains 'TurboZip.zip') 'TurboZip is in "Open with"'
    $capabilities = Get-Value 'HKLM:\SOFTWARE\RegisteredApplications' 'TurboZip'
    Assert ((Get-Value "HKLM:\$capabilities\FileAssociations" '.zip') -eq 'TurboZip.zip') 'TurboZip can be chosen as the default'
    Assert ((Get-Value "$classes\.zip") -eq $zipBefore) 'what opened a .zip still does'

    $folder = (New-Item -ItemType Directory "$env:TEMP\turbozip-menus-$(Get-Random)").FullName
    New-Item -ItemType Directory "$folder\folder" | Out-Null
    'x' | Set-Content "$folder\a.txt"
    turbozip compress "$folder\a.txt" -o "$folder\a.zip" | Out-Null
    $menus = Start-Menus $folder
    $found = @(Get-Content "$folder\menus.txt")
    foreach ($line in 'a.txt=True', 'folder=True', 'a.zip=True', 'loaded=True') { Assert ($found -contains $line) "context menu: $line" }
    Assert ((Install) -eq 0) 'installs while the menu is in use'
    Assert ((Test-Path "$app\turbozip-shell.dll") -and @(Get-ChildItem "$app\*.old").Count -eq 1) 'the new menu is in place and the one in use was set aside'
    $menus.Kill()
    $menus.WaitForExit()
    Remove-Item "$folder\menus.txt"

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
    foreach ($key in $ours) { Assert (-not (Test-Path -LiteralPath $key)) "$key is gone" }
    Assert ($null -eq (Get-Value 'HKLM:\SOFTWARE\RegisteredApplications' 'TurboZip')) 'TurboZip can no longer be chosen as the default'
    Assert ($null -eq (Get-Value "$classes\.zip\OpenWithProgids" 'TurboZip.zip')) 'TurboZip is no longer in "Open with"'
    Assert ((Get-Value "$classes\.zip") -eq $zipBefore) 'what opened a .zip before still does'

    $before = $before.TrimEnd(';')
    Set-RawPath $before
    Assert ((Install) -eq 0) 'installs again'
    Assert-Path "$before;$bin" 'the PATH gained one entry, without a trailing separator'
    $menus = Start-Menus $folder
    Assert ((Uninstall) -eq 0) 'uninstalls while the menu is in use'
    Assert-Path $before 'the PATH is what it was, without a trailing separator'
    # By its own name, it would still be deleted when Windows restarts, even if installed again before that.
    $pending = @(Get-ItemPropertyValue 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager' 'PendingFileRenameOperations' -ErrorAction SilentlyContinue)
    Assert (-not (Test-Path "$app\turbozip-shell.dll") -and -not ($pending -like '*\turbozip-shell.dll')) 'the menu in use was set aside'
    $menus.Kill()
    $menus.WaitForExit()
    Remove-Item -Recurse $folder
    if (Test-Path $app) {
        Assert (-not (Get-ChildItem $app -Exclude '*.old')) 'nothing else is left'
        Remove-Item -Recurse $app
    }
}
finally {
    foreach ($process in $window, $command, $menus) { if ($process -and -not $process.HasExited) { $process.Kill() } }
    $environment.SetValue('Path', $original, $originalKind)
}
