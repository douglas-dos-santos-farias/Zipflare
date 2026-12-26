# Zipflare

Compactador ZIP paralelo para .NET 10: comprime e extrai arquivos grandes usando todos os núcleos e lendo a entrada uma única vez. Gera ZIP (Zip64) padrão, que outras ferramentas abrem.

## Uso

```
zipflare compress <entradas...> -o <arquivo.zip> [--level 0-9] [--threads N] [--block-size 1m]
                  [--volume-size 100m] [--encrypt] [--overwrite | --skip-existing]
                  [--json] [--password-stdin]
zipflare extract <arquivo.zip> -d <pasta> [--threads N] [--include <nome>...]
                  [--overwrite | --skip-existing] [--json] [--password-stdin]
zipflare list <arquivo.zip> [--json]
zipflare test <arquivo.zip> [--json] [--password-stdin]
```

Exemplos:

```
zipflare compress dados.db -o dados.zip
zipflare compress fotos -o fotos.zip --volume-size 100m --encrypt
zipflare extract fotos.zip.001 -d restaurado
```

- Tamanhos são em bytes ou com sufixo binário `k`, `m`, `g`. `--block-size` vai de 64k a 16m; `--volume-size` começa em 64k.
- Com `--volume-size` são gerados `nome.zip.001`, `.002`...; para ler, informe o `.001`.
- Sem `--overwrite` ou `--skip-existing`, um destino que já existe é um erro.
- `--include` recebe nomes como aparecem em `list`; o nome de uma pasta inclui o que está dentro dela.
- Entradas, arquivos e nomes de `--include` que começam com `-` devem ser escritos como `./-nome`.
- `--threads` vai de 1 a 1024.
- A senha nunca é aceita como argumento: é pedida sem eco no terminal ou lida da entrada padrão (`--password-stdin`).

## Interface gráfica

```
dotnet run --project src/Zipflare.Gui -c Release
```

Uma janela (em inglês) para Windows e Linux: comprime arquivos e pastas com nível, senha, volumes e número de threads, abre um ZIP e extrai tudo ou só o que for selecionado, com progresso, velocidade, tempo restante e cancelamento.

- Arraste arquivos e pastas para comprimir. Um único `.zip` arrastado é aberto (de um conjunto em volumes, qualquer parte abre pelo `.001`); para compactar um `.zip`, use "Add files".
- Fechar a janela durante uma operação a cancela e apaga os temporários antes de sair.
- A janela também aceita pedidos na linha de comando, os mesmos do menu de contexto: `zipflare-gui <caminhos...>`, `--extract <zip>`, `--extract-here <zip>`, `--extract-to <zip>`, `--add <lista>` e `--compress <lista> <saída.zip>`. A lista é um arquivo UTF-8 com um caminho por linha.
- Os executáveis prontos, em Native AOT, estão nas [releases](https://github.com/douglas-dos-santos-farias/Turbozip/releases).

## Pacote NuGet

`Zipflare.Client` controla o executável a partir de .NET Framework 4.6.2+ e .NET: veja o [README do pacote](src/Zipflare.Client/README.md). O pacote é publicado no GitHub Packages deste repositório.

## Desempenho

Comparação com o 7-Zip em bancos de dados de 32 e 78 GB: [docs/benchmark.md](docs/benchmark.md).

## Instalação

Baixe da [última release](https://github.com/douglas-dos-santos-farias/Turbozip/releases) o arquivo do seu sistema. Nenhum deles precisa do .NET.

| Sistema | Como instalar |
|---|---|
| Windows (x64) | abra `zipflare-<versão>-win-x64-setup.exe` |
| Ubuntu 22.04, Debian 12 ou mais novos | `sudo apt install ./zipflare-<versão>-linux-x64.deb` |
| Fedora 35, RHEL 9 ou mais novos | `sudo dnf install ./zipflare-<versão>-linux-x64.rpm` |

O instalador traz a interface gráfica e o comando `zipflare`, disponível em qualquer terminal. No Windows, pede administrador, cria atalhos no menu Iniciar e na área de trabalho e inclui o comando no PATH do sistema: reabra os terminais que já estavam abertos. No Linux, a janela aparece no menu de aplicativos.

Quem instalou a v0.2.0 ou anterior, ainda com o nome antigo, deve desinstalá-la antes: o Zipflare é instalado como um programa novo.

**"O Windows protegeu o computador":** o aviso aparece porque o instalador não tem assinatura digital. Confira o SHA-256 como abaixo e escolha "Mais informações" > "Executar assim mesmo".

### Menu de contexto e arquivos `.zip`

No Windows, o clique com o botão direito em arquivos e pastas traz o submenu **Zipflare**: compactar, abrir e extrair. No Windows 11 ele fica em "Mostrar mais opções" (ou Shift+F10). A opção pode ser desmarcada na instalação.

O instalador não muda o programa que abre os `.zip`. Para usar o Zipflare, clique em "Make default for .zip" na tela inicial: no Windows, isso abre as Configurações, onde você confirma a escolha; no Linux, a troca é imediata (precisa do `xdg-utils`).

### Sem instalar

A release também traz a CLI e a GUI separadas, em `.zip` (Windows) e `.tar.gz` (Linux). No Windows, extraia a pasta inteira da GUI: o executável depende das bibliotecas ao lado dele.

### Conferir o download

Compare com o `SHA256SUMS` da release:

```
sha256sum -c SHA256SUMS --ignore-missing            # Linux
Get-FileHash .\zipflare-<versão>-win-x64-setup.exe   # Windows: compare com a linha do arquivo
```

## Publicar uma versão

```
git tag vX.Y.Z origin/main
git push origin vX.Y.Z
```

A tag cria a release e publica o pacote NuGet no GitHub Packages. Nunca reutilize uma versão: o feed manteria o pacote antigo. Se o workflow falhar, use "Re-run failed jobs", e não "Re-run all jobs": uma nova compilação deixaria a release diferente do pacote já enviado.

## Avisos

- **Os nomes dos arquivos continuam visíveis** em um ZIP com senha: qualquer pessoa pode listar o conteúdo.
- **A proteção por senha do ZIP (WinZip AES-256) deriva a chave com PBKDF2 de apenas 1.000 iterações**, o que é fraco contra ataques de dicionário. Use uma senha longa e aleatória.
- **Um banco de dados em uso não tem consistência garantida.** O arquivo é lido enquanto outro processo pode estar escrevendo nele; pare o banco ou compacte um backup/snapshot.
- Para gravar, a senha só pode ter caracteres ASCII imprimíveis (acentos impediriam outras ferramentas de abrir o arquivo) e no máximo 99 deles (o 7-Zip recusa senhas maiores).
- Ao ler ZipCrypto, uma senha com acentos é tentada apenas em UTF-8: um arquivo criado por uma ferramenta que usa outra codificação pode recusar a senha correta.
- ZipCrypto e Deflate64 são apenas lidos, e Deflate64 somente sem senha.
- Links simbólicos são ignorados com um aviso.

## Códigos de saída

| Código | Significado |
|---|---|
| 0 | sucesso |
| 1 | falha (inclui destino existente, recurso não suportado e caminho inseguro) |
| 2 | erro de uso |
| 3 | senha errada ou ausente |
| 4 | arquivo corrompido |
| 5 | cancelado |

`Ctrl+C` cancela a operação e apaga os arquivos temporários.

## Protocolo `--json`

A saída padrão traz um objeto JSON por linha, todos com `"v":1` e `"type"`:

| `type` | Campos |
|---|---|
| `start` | `totalBytes` |
| `progress` | `bytes`, `totalBytes`, `entry`, `bytesPerSecond` (no máximo um a cada 100 ms) |
| `entry` | `name`, `size`, `compressedSize`, `modified` (ISO 8601), `encrypted` (booleano); só em `list` |
| `warning` | `message` |
| `error` | `code`, `message` |
| `done` | `elapsedMs` |

- Uma operação bem-sucedida emite `start`, depois `progress`/`entry`/`warning`, e termina com `done`. Avisos podem vir antes do `start`.
- Uma falha termina com `error`, sem `done`, e pode não ter `start`.
- Um `progress` de 100% não é garantido: o fim é o `done`.
- `code` é um destes: `failure`, `usage`, `wrongPassword`, `corruptArchive`, `unsupportedFeature`, `unsafePath`, `destinationExists`, `cancelled`.

Com `--password-stdin` (em UTF-8), a primeira linha é a senha, vazia se não houver; envie-a sempre. Depois dela, uma linha `cancel` cancela a operação.

## Desenvolvimento

```
dotnet build -c Release
dotnet test -c Release
dotnet publish src/Zipflare.Cli -c Release -r win-x64 -o publish   # ou linux-x64
installer/build-shell.ps1 -Out artifacts/shell -Test               # menu de contexto, só no Windows
```

- O menu de contexto precisa das ferramentas de build do Visual C++ (Build Tools do Visual Studio, "Desenvolvimento para desktop com C++"). O teste não altera o registro da máquina.
- Os testes de integração precisam do 7-Zip: defina `ZIPFLARE_7Z`, coloque `7z` no PATH ou instale em `C:\Program Files\7-Zip`.
- `ZIPFLARE_EXE` faz os testes da CLI rodarem contra um executável publicado.
- `ZIPFLARE_LARGE_TESTS=1` liga o teste de 4,1 GiB (grava vários GiB em disco).
- A publicação Native AOT exige o compilador C++ da plataforma. No Windows:

  ```
  winget install --id Microsoft.VisualStudio.BuildTools --source winget --override "--passive --wait --add Microsoft.VisualStudio.Workload.VCTools --includeRecommended"
  ```

  Se ela falhar com `'vswhere.exe' is not recognized`, acrescente `C:\Program Files (x86)\Microsoft Visual Studio\Installer` ao PATH do terminal.

### Instaladores

O instalador do Windows precisa do Inno Setup 6 (`winget install --id JRSoftware.InnoSetup --source winget`). No PowerShell:

```
dotnet publish src/Zipflare.Cli -c Release -r win-x64 -o artifacts/cli
dotnet publish src/Zipflare.Gui -c Release -r win-x64 -o artifacts/gui
installer/build-setup.ps1 -Version 0.0.0-dev -Cli artifacts/cli -Gui artifacts/gui -Out artifacts/setup
```

Os pacotes Linux precisam do Docker e dos executáveis Linux, que podem vir de uma execução do CI. No PowerShell:

```
gh run download <id> -p '*-linux-x64' -D artifacts/linux
docker run --rm -v "${PWD}:/w" -w /w -e VERSION=0.0.0-dev -e CLI_DIR=artifacts/linux/cli-linux-x64 -e GUI_DIR=artifacts/linux/gui-linux-x64 goreleaser/nfpm:v2.49.2 package -f installer/nfpm.yaml -p deb -t artifacts/linux/zipflare.deb   # ou rpm
```

`installer/test-setup.ps1` e `installer/test-packages.sh` instalam, usam e removem de verdade. O primeiro altera o PATH da máquina durante o teste e, fora do CI, só roda com `-Force`.

Licença: MIT. Os componentes de terceiros distribuídos com o programa estão em [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt); ao mudar a versão de um pacote, restaure e rode `installer/build-notices.ps1`.
