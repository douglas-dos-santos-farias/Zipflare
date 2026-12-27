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

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/start-dark.png">
  <img src="docs/images/start-light.png" alt="Zipflare start screen: drop files or folders to compress them" width="800">
</picture>

</div>

## Por que o Zipflare

Ao gerar um ZIP, o 7-Zip comprime um arquivo grande em uma única thread. O Zipflare divide a entrada em blocos e os comprime em paralelo, e o resultado continua sendo um ZIP padrão. Em um SQLite de 32 GB: 85 s contra 58 min 40 s do 7-Zip, com um ZIP 6,8% maior ([método e limites](docs/benchmark.md), em inglês).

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

O instalador ainda não tem assinatura digital: no aviso "O Windows protegeu o computador", confira o SHA-256 com o `SHA256SUMS` da release e escolha "Mais informações" > "Executar assim mesmo". Quem instalou a v0.2.0 ou anterior deve desinstalá-la antes.

## Linha de comando

```
zipflare compress dados.db -o dados.zip
zipflare compress fotos -o fotos.zip --volume-size 100m --encrypt
zipflare extract fotos.zip.001 -d restaurado
```

## Mais

Em inglês: [referência da linha de comando](docs/cli.md), [pacote .NET](src/Zipflare.Client/README.md), [como contribuir](CONTRIBUTING.md) e [avisos de segurança](README.md#security-notes).

## Licença

[MIT](LICENSE). Componentes de terceiros: [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
