# Command line reference

```
zipflare compress <inputs...> -o <archive.zip> [--level 0-9] [--threads N] [--block-size 1m]
                  [--volume-size 100m] [--encrypt] [--overwrite | --skip-existing]
                  [--json] [--password-stdin]
zipflare extract <archive.zip> -d <folder> [--threads N] [--include <name>...]
                  [--overwrite | --skip-existing] [--json] [--password-stdin]
zipflare list <archive.zip> [--json]
zipflare test <archive.zip> [--json] [--password-stdin]
```

- The default level is 6.
- Sizes are in bytes or with a binary suffix `k`, `m`, `g`. `--block-size` goes from 64k to 16m; `--volume-size` starts at 64k.
- `--volume-size` produces `name.zip.001`, `.002`, ...; to read them, pass the `.001`.
- Without `--overwrite` or `--skip-existing`, an existing destination is an error.
- `--include` takes names as `list` shows them; a folder name includes its content.
- Inputs, archives and `--include` names that start with `-` must be written as `./-name`.
- `--threads` goes from 1 to 1024.
- A password is never taken as an argument: it is asked for without echo, or read from standard input (`--password-stdin`).

`Ctrl+C` cancels the operation and deletes the temporary files.

## Exit codes

| Code | Meaning |
|---|---|
| 0 | success |
| 1 | failure (includes existing destination, unsupported feature and unsafe path) |
| 2 | usage error |
| 3 | wrong or missing password |
| 4 | corrupt archive |
| 5 | cancelled |

## `--json` protocol

Standard output carries one JSON object per line, all with `"v":1` and `"type"`:

| `type` | Fields |
|---|---|
| `start` | `totalBytes` |
| `progress` | `bytes`, `totalBytes`, `entry`, `bytesPerSecond` (at most one every 100 ms) |
| `entry` | `name`, `size`, `compressedSize`, `modified` (ISO 8601), `encrypted` (boolean); `list` only |
| `warning` | `message` |
| `error` | `code`, `message` |
| `done` | `elapsedMs` |

- A successful operation emits `start`, then `progress`/`entry`/`warning`, and ends with `done`. Warnings may come before `start`.
- A failure ends with `error`, without `done`, and may have no `start`.
- A `progress` of 100% is not guaranteed: `done` marks the end.
- `code` is one of `failure`, `usage`, `wrongPassword`, `corruptArchive`, `unsupportedFeature`, `unsafePath`, `destinationExists`, `cancelled`.

With `--password-stdin` (UTF-8), the first line is the password, empty if there is none; always send it. After it, a `cancel` line cancels the operation.

## Desktop app arguments

The app takes the same requests as the context menu: `zipflare-gui <paths...>`, `--extract <zip>`, `--extract-here <zip>`, `--extract-to <zip>`, `--add <list>` and `--compress <list> <output.zip>`. The list is a UTF-8 file with one path per line.
