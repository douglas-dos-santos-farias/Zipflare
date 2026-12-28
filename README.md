<div align="center">

<img src="installer/zipflare.png" alt="" width="96">

# Zipflare

**Parallel ZIP for big files.** Compresses and extracts on every core, reading the input only once.

[![CI](https://github.com/douglas-dos-santos-farias/Zipflare/actions/workflows/ci.yml/badge.svg)](https://github.com/douglas-dos-santos-farias/Zipflare/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/douglas-dos-santos-farias/Zipflare)](https://github.com/douglas-dos-santos-farias/Zipflare/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)
![Platforms](https://img.shields.io/badge/platform-Windows%20%7C%20Linux-informational)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)

**English** · [Português](README.pt-BR.md)

</div>

https://github.com/user-attachments/assets/89d74193-6d4e-45b0-96d3-24bb9aa3f988

## Why Zipflare

Compressing a single large file on one thread can take hours. Zipflare splits the input into blocks and compresses them in parallel, and the output is still a standard ZIP.

| Input | Compress | Extract | ZIP size (% of input) |
|---|---:|---:|---:|
| SQLite database, 32.2 GB | 85 s (386 MB/s) | 173 s | ~11.6 GB (36%) |
| DuckDB database, 77.8 GB | 6 min 35 s (202 MB/s) | 7 min 18 s | ~57.7 GB (74%) |

One run each on a 6-core Ryzen 5 5500, default level, measured on a pre-release build. [Method, limits and comparison](docs/benchmark.md).

### ZIP size compared with 7-Zip

Both tools writing ZIP at their default level. Zipflare trades a slightly larger file for the speed:

| Input | Original | 7-Zip | Zipflare | Difference |
|---|---:|---:|---:|---:|
| SQLite database (TPC-H SF30) | 32.2 GB | 33.69% (~10.9 GB) | 35.99% (~11.6 GB) | +6.8% (~0.7 GB) |
| DuckDB database (TPC-H SF300) | 77.8 GB | 71.54% (~55.7 GB) | 74.14% (~57.7 GB) | +3.6% (~2.0 GB) |
| [Generated data](bench/gen-data.cs) | 50 GB | 36.61% (~18.3 GB) | 37.96% (~19.0 GB) | +3.7% (~0.7 GB) |

Percentages are of the original size; sizes in GB are calculated from them. Same machine and build as above, one run each.

## Features

- **Parallel compression and extraction** with bounded memory (under 260 MB in the benchmark above).
- **Standard ZIP and Zip64** output that other tools open.
- **WinZip AES-256** passwords, and **split volumes** (`.zip.001`, `.002`, ...).
- **Reads ZipCrypto and Deflate64** archives.
- **Desktop app** for Windows and Linux, light and dark, with drag and drop, progress, speed, time left and cancel.
- **Command line** with a [line-delimited JSON protocol](docs/cli.md) for scripts.
- **[.NET client package](src/Zipflare.Client/README.md)** for .NET Framework 4.6.2+ and .NET.
- **Native AOT** binaries: no .NET runtime to install.

## Screenshots

<table>
<tr><th>Compress</th><th>Browse and extract</th></tr>
<tr>
<td><picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/compress-dark.png">
  <img src="docs/images/compress-light.png" alt="New archive: inputs, level, password, volumes and threads">
</picture></td>
<td><picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/archive-dark.png">
  <img src="docs/images/archive-light.png" alt="An open archive with size, packed size and ratio of each entry">
</picture></td>
</tr>
</table>

<div align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/progress-dark.png">
  <img src="docs/images/progress-light.png" alt="Compression in progress: percentage, speed and time left" width="640">
</picture>
</div>

## Install

Download the file for your system from the [latest release](https://github.com/douglas-dos-santos-farias/Zipflare/releases/latest).

| System | How to install |
|---|---|
| Windows (x64) | run `zipflare-<version>-win-x64-setup.exe` |
| Ubuntu 22.04, Debian 12 or newer | `sudo apt install ./zipflare-<version>-linux-x64.deb` |
| Fedora 35, RHEL 9 or newer | `sudo dnf install ./zipflare-<version>-linux-x64.rpm` |

The installers bring the desktop app and the `zipflare` command. On Windows the setup asks for administrator rights, creates Start menu and desktop shortcuts and adds the command to the system PATH (reopen terminals that were already open).

> **"Windows protected your PC":** the installer is not code-signed yet. Verify the SHA-256 as below, then choose "More info" > "Run anyway".

**Portable:** the release also has the CLI and the app on their own, as `.zip` (Windows) and `.tar.gz` (Linux). On Windows, extract the whole app folder: the executable needs the libraries next to it.

**Verify the download** against the release's `SHA256SUMS`:

```
sha256sum -c SHA256SUMS --ignore-missing             # Linux
Get-FileHash .\zipflare-<version>-win-x64-setup.exe   # Windows: compare with the file's line
```

### Context menu and `.zip` files

On Windows, right-clicking files and folders shows a **Zipflare** submenu to compress, open and extract (on Windows 11, under "Show more options" or Shift+F10). It can be unchecked during setup.

The installer does not change which program opens `.zip` files. To use Zipflare, click "Make default for .zip" on the start screen: on Windows this opens Settings, where you confirm; on Linux it applies at once (needs `xdg-utils`).

## Command line

The `zipflare` command does everything the app does, and is made for scripts and scheduled jobs.

| Command | What it does |
|---|---|
| `compress <inputs...> -o <zip>` | Creates a ZIP from files and folders |
| `extract <zip> -d <folder>` | Extracts everything, or only what `--include` names |
| `list <zip>` | Shows size, packed size, date and name of each entry |
| `test <zip>` | Reads every entry and checks its integrity, writing nothing |

### Compress

```
zipflare compress data.db -o data.zip
zipflare compress data.db photos -o backup.zip --level 9
zipflare compress photos -o photos.zip --volume-size 100m --encrypt
```

### Inspect and extract

```
zipflare list backup.zip
zipflare test backup.zip
zipflare extract backup.zip -d restored
zipflare extract backup.zip -d restored --include photos --overwrite
zipflare extract photos.zip.001 -d restored
```

### Options

| Option | Applies to | Meaning |
|---|---|---|
| `--level 0-9` | compress | 0 only stores, 9 is the smallest; the default is 6 |
| `--threads N` | compress, extract | threads to use; by default, one per core |
| `--block-size 1m` | compress | size of each block compressed in parallel, from 64k to 16m |
| `--volume-size 100m` | compress | splits the archive into `.zip.001`, `.002`, ... |
| `--encrypt` | compress | protects with a password (WinZip AES-256) |
| `--include <name>...` | extract | only these entries; a folder brings its content |
| `--overwrite`, `--skip-existing` | compress, extract | what to do when the destination exists; without them it is an error |
| `--password-stdin` | compress, extract, test | reads the password from standard input |
| `--json` | all | prints one JSON object per line |

### Scripts and automation

The exit code tells what happened: `0` success, `1` failure, `2` usage error, `3` wrong or missing password, `4` corrupt archive, `5` cancelled.

A password is never an argument, so it does not show in the process list or in the shell history:

```bash
printf '%s\n' "$BACKUP_PASSWORD" | zipflare compress data.db -o data.zip --encrypt --password-stdin
```

With `--json`, progress and results are easy to parse:

```
$ zipflare list data.zip --json
{"type":"start","v":1,"totalBytes":2000000}
{"type":"entry","v":1,"name":"data.db","size":2000000,"compressedSize":9772,"modified":"2026-12-26T22:45:42-03:00","encrypted":false}
{"type":"done","v":1,"elapsedMs":60}
```

The [command line reference](docs/cli.md) documents every rule and the full protocol.

## Security notes

- **File names stay visible** in a password-protected ZIP: anyone can list the content.
- **WinZip AES-256 derives the key with only 1,000 PBKDF2 iterations**, which is weak against dictionary attacks. Use a long, random password.
- **A database in use has no consistency guarantee.** Stop it, or compress a backup or snapshot.
- When writing, a password is limited to 99 printable ASCII characters, so that other tools can open the file.
- When reading ZipCrypto, a password with accents is only tried as UTF-8.
- ZipCrypto and Deflate64 are read-only, and Deflate64 only without a password.
- Symbolic links are skipped with a warning.

## Contributing

Building, testing and releasing are described in [CONTRIBUTING.md](CONTRIBUTING.md). Issues and pull requests are welcome.

## License

[MIT](LICENSE). Third-party components shipped with the program are listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
