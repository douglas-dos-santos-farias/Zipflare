# Zipflare.Client

Drives the Zipflare executable (parallel ZIP, Zip64, AES-256, split volumes) from .NET Framework 4.6.2+, .NET Core and .NET 5+. The package carries the `win-x64` and `linux-x64` executables and copies them to `zipflare/{rid}/` in the build and publish output.

## Installation

The package is on GitHub Packages, which requires a token even for public packages. Create a personal access token (classic) with `read:packages` and register the feed once:

```
dotnet nuget add source "https://nuget.pkg.github.com/douglas-dos-santos-farias/index.json" --name zipflare --username YOUR_USER --password YOUR_TOKEN
dotnet add package Zipflare.Client
```

On Linux, add `--store-password-in-clear-text` to the first command. Do not commit a `nuget.config` with the token. GitHub Actions in another repository must be granted access to the package.

## Usage

```csharp
using Zipflare.Client;

var client = new ZipflareClient();
var progress = new Progress<ZipflareProgress>(p => Console.WriteLine($"{p.ProcessedBytes} of {p.TotalBytes}"));
using var cancel = new CancellationTokenSource(TimeSpan.FromHours(1));

var result = await client.CompressAsync(
    new[] { "data.db" }, "data.zip", new CompressOptions { Password = password }, progress, cancel.Token);

foreach (var warning in result.Warnings)
    Console.WriteLine(warning);
```

There are also `ExtractAsync`, `TestAsync` and `ListAsync`. Options left unset use the command line defaults (level 6, 1 MiB blocks, one thread per core).

Outside `win-x64` and `linux-x64`, or to use another executable, set `ZipflareClientOptions.ExecutablePath`.

On Linux the executable needs glibc 2.35 or newer (Ubuntu 22.04+, Debian 12+); it does not run on musl (Alpine). The client marks the file as executable; if the process does not own it (container with `USER`), do it in the image: `RUN chmod +x /app/zipflare/linux-x64/zipflare`.

## Errors

| Exception | When |
|---|---|
| `WrongPasswordException` | wrong or missing password |
| `CorruptArchiveException` | corrupt archive or missing volume |
| `DestinationExistsException` | the destination exists and `ExistingFiles` is `Fail` |
| `UnsupportedFeatureException` | a feature Zipflare does not read |
| `UnsafePathException` | an entry would leave the destination folder |
| `ZipflareUsageException` | option out of range |
| `ZipflareException` | base of the above, and any other failure |
| `OperationCanceledException` | cancellation |
| `ArgumentException` | empty password or one with a line break, empty selection, command line too long |
| `FileNotFoundException` | the executable was not found |

## Cancellation

The `CancellationToken` asks the process to stop, and it deletes its temporary files. If it does not exit within `CancelTimeout` (10 s by default), it is killed and the client deletes them. A cancellation that arrives after the operation finished does not throw: the result is on disk.

## Limitations

- If your process dies, a `zipflare` already started keeps running until it finishes.
- On Windows the command line holds about 32 thousand characters: for many files, pass the folder.
- With an `ExecutablePath` from a version older than this package, a forced kill may leave temporary files behind.
- A forced kill in the middle of swapping volumes with `Overwrite` may leave the old volumes as `*.tmp`; the client does not delete them.

## Password notes

- File names stay visible in a password-protected ZIP.
- WinZip AES-256 derives the key with only 1,000 PBKDF2 iterations: use a long, random password.
- When writing, a password is limited to 99 printable ASCII characters.
- The password never goes on the command line: it is sent through the process's standard input.
