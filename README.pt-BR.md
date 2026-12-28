<div align="center">

<img src="installer/zipflare.png" alt="" width="96">

# Zipflare

**ZIP paralelo para arquivos grandes.** Comprime e extrai em todos os núcleos, lendo a entrada uma única vez.

[![CI](https://github.com/douglas-dos-santos-farias/Zipflare/actions/workflows/ci.yml/badge.svg)](https://github.com/douglas-dos-santos-farias/Zipflare/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/douglas-dos-santos-farias/Zipflare)](https://github.com/douglas-dos-santos-farias/Zipflare/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)
![Platforms](https://img.shields.io/badge/platform-Windows%20%7C%20Linux-informational)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)

[English](README.md) · **Português**

</div>

https://github.com/user-attachments/assets/89d74193-6d4e-45b0-96d3-24bb9aa3f988

## Por que o Zipflare

Comprimir um arquivo grande em uma única thread pode levar horas. O Zipflare divide a entrada em blocos e os comprime em paralelo, e o resultado continua sendo um ZIP padrão. Um SQLite de 32 GB é comprimido em 85 s num processador de 6 núcleos ([método, limites e comparação](docs/benchmark.md), em inglês).

### Tamanho do ZIP comparado com o 7-Zip

Os dois programas gerando ZIP no nível padrão. O Zipflare troca um arquivo um pouco maior pela velocidade:

| Entrada | Original | 7-Zip | Zipflare | Diferença |
|---|---:|---:|---:|---:|
| Banco SQLite (TPC-H SF30) | 32,2 GB | 33,69% (~10,9 GB) | 35,99% (~11,6 GB) | +6,8% (~0,7 GB) |
| Banco DuckDB (TPC-H SF300) | 77,8 GB | 71,54% (~55,7 GB) | 74,14% (~57,7 GB) | +3,6% (~2,0 GB) |
| [Dados gerados](bench/gen-data.cs) | 50 GB | 36,61% (~18,3 GB) | 37,96% (~19,0 GB) | +3,7% (~0,7 GB) |

As porcentagens são do tamanho original; os tamanhos em GB foram calculados a partir delas. Uma rodada de cada, num Ryzen 5 5500 de 6 núcleos, com uma versão anterior ao lançamento.

## Capturas

<table>
<tr><th>Comprimir</th><th>Navegar e extrair</th></tr>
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

## Instalação

Baixe da [última release](https://github.com/douglas-dos-santos-farias/Zipflare/releases/latest) o arquivo do seu sistema. Nenhum deles precisa do .NET.

| Sistema | Como instalar |
|---|---|
| Windows (x64) | abra `zipflare-<versão>-win-x64-setup.exe` |
| Ubuntu 22.04, Debian 12 ou mais novos | `sudo apt install ./zipflare-<versão>-linux-x64.deb` |
| Fedora 35, RHEL 9 ou mais novos | `sudo dnf install ./zipflare-<versão>-linux-x64.rpm` |

O instalador ainda não tem assinatura digital: no aviso "O Windows protegeu o computador", confira o SHA-256 com o `SHA256SUMS` da release e escolha "Mais informações" > "Executar assim mesmo".

## Linha de comando

```
zipflare compress dados.db fotos -o backup.zip --level 9
zipflare compress fotos -o fotos.zip --volume-size 100m --encrypt
zipflare list backup.zip
zipflare test backup.zip
zipflare extract backup.zip -d restaurado --include fotos --overwrite
```

| Opção | Para que serve |
|---|---|
| `--level 0-9` | 0 só armazena, 9 gera o menor arquivo; o padrão é 6 |
| `--threads N` | número de threads; por padrão, uma por núcleo |
| `--volume-size 100m` | divide em `.zip.001`, `.002`... |
| `--encrypt` | protege com senha (WinZip AES-256) |
| `--include <nome>...` | extrai só essas entradas; uma pasta leva o conteúdo |
| `--overwrite`, `--skip-existing` | o que fazer se o destino existe; sem elas é um erro |
| `--password-stdin` | lê a senha da entrada padrão |
| `--json` | um objeto JSON por linha |

Códigos de saída: `0` sucesso, `1` falha, `2` erro de uso, `3` senha errada ou ausente, `4` arquivo corrompido, `5` cancelado.

## Mais

Em inglês: [referência da linha de comando](docs/cli.md), [pacote .NET](src/Zipflare.Client/README.md), [como contribuir](CONTRIBUTING.md) e [avisos de segurança](README.md#security-notes).

## Licença

[MIT](LICENSE). Componentes de terceiros: [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
