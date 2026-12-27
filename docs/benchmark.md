# Benchmark: Zipflare vs 7-Zip

Measured on 2026-12-23 with [`bench/benchmark.ps1`](../bench/benchmark.ps1), one run per tool and input.

**These numbers are not from a released binary.** Zipflare was built on the spot, JIT-compiled (no Native AOT), from that day's code.

## Environment

- AMD Ryzen 5 5500, 6 cores / 12 threads; input, ZIP and extracted files on the same SSD.
- 7-Zip 26.03 (x64), ZIP format at its default level. Zipflare at its default level (6).
- Inputs prepared with [`bench/get-tpch.ps1`](../bench/get-tpch.ps1): TPC-H SF30 in SQLite and TPC-H SF300 in DuckDB.

## Results

| Input | Tool | Compress (s) | Compress (MB/s) | Extract (s) | ZIP (% of original) | Peak memory (MB) |
|---|---|---:|---:|---:|---:|---:|
| SQLite SF30 (32.2 GB) | Zipflare | 85.4 | 386 | 172.7 | 35.99 | 195 |
| | 7-Zip | 3519.7 | 9 | 200.5 | 33.69 | 22 |
| DuckDB SF300 (77.8 GB) | Zipflare | 394.8 | 202 | 437.8 | 74.14 | 253 |
| | 7-Zip | 3732.2 | 21 | 537.2 | 71.54 | 22 |

The hash of every extracted file was checked against the original.

## Design goals

| Goal | SQLite SF30 | DuckDB SF300 |
|---|---|---|
| Compression at least 5x faster (or limited by the disk) | met: 41.2x | met: 9.5x |
| ZIP at most 5% larger | **not met: +6.8%** (accepted) | met: +3.6% |
| Peak memory under 1 GB | met: 195 MB | met: 253 MB |

The extra size on SQLite was accepted: the default level stays 6, and whoever wants a smaller ZIP picks another level.

## Limits of this measurement

- A single run: there is no measure of the variation between runs.
- Two inputs, both TPC-H databases. Other kinds of files may give other ratios.
