<# Rebuilds THIRD-PARTY-NOTICES.txt from the license files in the NuGet cache. Run it after changing a
   package version (restore first); NoticesTests fails while the file is behind. #>
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$cache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $HOME '.nuget/packages' }

# The versions actually restored, so the transitive ones (Skia, HarfBuzz, ANGLE) are right too.
$versions = @{}
foreach ($project in 'Turbozip.Cli', 'Turbozip.Gui') {
    $assets = Get-Content "$repo/src/$project/obj/project.assets.json" -Raw | ConvertFrom-Json
    foreach ($name in $assets.libraries.PSObject.Properties.Name) {
        $id, $version = $name -split '/'
        $versions[$id] = $version
    }
}

function Read-Package($id, $file) {
    [IO.File]::ReadAllText("$cache/$($id.ToLowerInvariant())/$($versions[$id])/$file").Trim()
}

$mit = @'
Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
associated documentation files (the "Software"), to deal in the Software without restriction, including
without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the
following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial
portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT
LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO
EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE
USE OR OTHER DEALINGS IN THE SOFTWARE.
'@

$out = [Text.StringBuilder]::new()
function Add-Section($title, $text) {
    [void]$out.Append("`n" + ('=' * 100) + "`n$title`n" + ('=' * 100) + "`n`n$text`n")
}

[void]$out.Append("TurboZip includes the third-party software listed below, each under its own license.`n")

$runtime = 'Microsoft.NETCore.App.Runtime.NativeAOT.win-x64'
# Not a library of the projects: it follows the compiler's version.
$versions[$runtime] = $versions['Microsoft.DotNet.ILCompiler']
Add-Section ".NET runtime $($versions[$runtime]) (MIT)" ((Read-Package $runtime 'LICENSE.TXT') + "`n`n" + (Read-Package $runtime 'THIRD-PARTY-NOTICES.TXT'))

Add-Section "System.CommandLine $($versions['System.CommandLine']) (MIT)" "Copyright (c) .NET Foundation and Contributors`n`n$mit"
Add-Section "System.IO.Hashing $($versions['System.IO.Hashing']) (MIT)" ("Copyright (c) .NET Foundation and Contributors`n`n$mit`n`n" + (Read-Package 'System.IO.Hashing' 'THIRD-PARTY-NOTICES.TXT'))
Add-Section "Avalonia $($versions['Avalonia']) (MIT)" "Copyright 2013-2026 (c) The AvaloniaUI Project`n`n$mit"
Add-Section "MicroCom.Runtime $($versions['MicroCom.Runtime']) (MIT)" "Copyright 2021 (c) Nikita Tsukanov`n`n$mit"
Add-Section "Tmds.DBus.Protocol $($versions['Tmds.DBus.Protocol']) (MIT)" "Copyright (c) Tom Deseyn`n`n$mit"
Add-Section "CommunityToolkit.Mvvm $($versions['CommunityToolkit.Mvvm']) (MIT)" ((Read-Package 'CommunityToolkit.Mvvm' 'License.md') + "`n`n" + (Read-Package 'CommunityToolkit.Mvvm' 'ThirdPartyNotices.txt'))
Add-Section "SkiaSharp $($versions['SkiaSharp']) and HarfBuzzSharp $($versions['HarfBuzzSharp']), with Skia and HarfBuzz" ((Read-Package 'SkiaSharp' 'LICENSE.txt') + "`n`n" + (Read-Package 'SkiaSharp.NativeAssets.Win32' 'THIRD-PARTY-NOTICES.txt'))
Add-Section "ANGLE, Avalonia.Angle.Windows.Natives $($versions['Avalonia.Angle.Windows.Natives']) (Windows only)" (Read-Package 'Avalonia.Angle.Windows.Natives' 'LICENSE')
Add-Section 'Inter font (SIL Open Font License 1.1)' ([IO.File]::ReadAllText("$PSScriptRoot/licenses/Inter-OFL.txt").Trim())

[IO.File]::WriteAllText("$repo/THIRD-PARTY-NOTICES.txt", ($out.ToString() -replace "`r`n", "`n"), [Text.UTF8Encoding]::new($false))
