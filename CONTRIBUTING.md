# Contributing

Zipflare is .NET 10, layered as Domain, Application and Infrastructure under `src/`, with the CLI, the Avalonia app and the .NET client on top.

## Build and test

```
dotnet build -c Release
dotnet test -c Release
dotnet run --project src/Zipflare.Gui -c Release
dotnet publish src/Zipflare.Cli -c Release -r win-x64 -o publish   # or linux-x64
installer/build-shell.ps1 -Out artifacts/shell -Test              # context menu, Windows only
```

- The context menu needs the Visual C++ build tools ("Desktop development with C++"). Its test does not change the machine's registry.
- Integration tests need 7-Zip: set `ZIPFLARE_7Z`, put `7z` on the PATH or install it in `C:\Program Files\7-Zip`.
- `ZIPFLARE_EXE` runs the CLI tests against a published executable.
- `ZIPFLARE_LARGE_TESTS=1` enables the 4.1 GiB test (writes several GiB to disk).
- Native AOT publishing needs the platform's C++ compiler. On Windows:

  ```
  winget install --id Microsoft.VisualStudio.BuildTools --source winget --override "--passive --wait --add Microsoft.VisualStudio.Workload.VCTools --includeRecommended"
  ```

  If it fails with `'vswhere.exe' is not recognized`, add `C:\Program Files (x86)\Microsoft Visual Studio\Installer` to the terminal's PATH.

## README screenshots

After changing the interface, redraw them (PowerShell):

```
$env:ZIPFLARE_SCREENSHOTS = "$PWD/docs/images"; dotnet test tests/Zipflare.Gui.Tests --filter Screenshots; $env:ZIPFLARE_SCREENSHOTS = $null
```

## Installers and packages

The Windows installer needs Inno Setup 6 (`winget install --id JRSoftware.InnoSetup --source winget`). In PowerShell:

```
dotnet publish src/Zipflare.Cli -c Release -r win-x64 -o artifacts/cli
dotnet publish src/Zipflare.Gui -c Release -r win-x64 -o artifacts/gui
installer/build-setup.ps1 -Version 0.0.0-dev -Cli artifacts/cli -Gui artifacts/gui -Out artifacts/setup
```

The Linux packages need Docker and the Linux executables, which can come from a CI run:

```
gh run download <id> -p '*-linux-x64' -D artifacts/linux
docker run --rm -v "${PWD}:/w" -w /w -e VERSION=0.0.0-dev -e CLI_DIR=artifacts/linux/cli-linux-x64 -e GUI_DIR=artifacts/linux/gui-linux-x64 goreleaser/nfpm:v2.49.2 package -f installer/nfpm.yaml -p deb -t artifacts/linux/zipflare.deb   # or rpm
```

`installer/test-setup.ps1` and `installer/test-packages.sh` install, use and remove for real. The first changes the machine's PATH while it runs and, outside CI, needs `-Force`.

When a package version changes, restore and run `installer/build-notices.ps1`.

## Releasing

```
git tag vX.Y.Z origin/main
git push origin vX.Y.Z
```

The tag creates the release and publishes the NuGet package to GitHub Packages. Never reuse a version: the feed would keep the old package. If the workflow fails, use "Re-run failed jobs", not "Re-run all jobs": a new build would leave the release different from the package already sent.
