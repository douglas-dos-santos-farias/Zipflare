# Benchmark: TurboZip × 7-Zip

Medido em 2026-12-23, com [`bench/benchmark.ps1`](../bench/benchmark.ps1), 1 rodada por ferramenta e por entrada.

**Estes números não são do binário 0.1.0.** O TurboZip foi compilado na hora, em JIT (sem Native AOT), com o código
daquele dia. A release 0.1.0 publicada não foi medida.

## Ambiente

- AMD Ryzen 5 5500, 6 núcleos / 12 threads; entrada, ZIP e arquivos extraídos no mesmo SSD.
- 7-Zip 26.03 (x64), formato ZIP no nível padrão. TurboZip no nível padrão (6).
- Entradas preparadas com [`bench/get-tpch.ps1`](../bench/get-tpch.ps1): TPC-H SF30 em SQLite e TPC-H SF300 em DuckDB.

## Resultados

| Entrada | Ferramenta | Comprimir (s) | Comprimir (MB/s) | Extrair (s) | ZIP (% do original) | Pico de memória (MB) |
|---|---|---:|---:|---:|---:|---:|
| SQLite SF30 (32,2 GB) | TurboZip | 85,4 | 386 | 172,7 | 35,99 | 195 |
| | 7-Zip | 3519,7 | 9 | 200,5 | 33,69 | 22 |
| DuckDB SF300 (77,8 GB) | TurboZip | 394,8 | 202 | 437,8 | 74,14 | 253 |
| | 7-Zip | 3732,2 | 21 | 537,2 | 71,54 | 22 |

Cada arquivo extraído teve o hash conferido contra o original.

## Critérios do design (seção 3)

| Critério | SQLite SF30 | DuckDB SF300 |
|---|---|---|
| Compressão pelo menos 5× mais rápida (ou limitada pelo disco) | atendido: 41,2× | atendido: 9,5× |
| ZIP no máximo 5% maior | **não atendido: +6,8%** (aceito) | atendido: +3,6% |
| Pico de memória abaixo de 1 GB | atendido: 195 MB | atendido: 253 MB |

O excesso de tamanho no SQLite foi aceito: o nível padrão continua 6, e quem quiser um ZIP menor escolhe outro nível.

## Limites da medição

- Uma rodada só: não há medida da variação entre execuções.
- Duas entradas, ambas bancos de dados TPC-H. Outros tipos de arquivo podem dar outra proporção.
