# Instaladores do Turbozip: plano de implementação

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** a release passa a trazer um `setup.exe` para Windows e pacotes `.deb` e `.rpm` para Linux, testados por instalação e remoção reais antes de publicar.

**Architecture:** tudo o que é de instalador fica em `installer/`. O `release.yml` ganha um job por sistema, que empacota os binários já produzidos pelo CI, instala, verifica e desinstala; o job `release` só junta os arquivos. O código do produto muda em dois pontos da GUI.

**Tech Stack:** Inno Setup 6, nfpm 2.49.2, PowerShell, bash, Docker, GitHub Actions.

**Spec:** `docs/superpowers/specs/2026-12-25-turbozip-installers-design.md`

Este é o primeiro de dois planos. O menu de contexto (seção 5), a associação com `.zip` (5.5) e os argumentos da GUI (5.2) terão plano próprio depois deste.

## Global Constraints

- Arquivos: `turbozip-<versão>-win-x64-setup.exe`, `turbozip-<versão>-linux-x64.deb` e `.rpm`. Os artefatos atuais (`.zip`, `.tar.gz`, `.nupkg`) não mudam.
- Windows: administrador, todos os usuários, `C:\Program Files\Turbozip`, só x64. Só `bin\` entra no PATH do sistema (`HKLM`).
- Nome mostrado às pessoas: `TurboZip`. Assistente em inglês e português do Brasil.
- Linux: glibc 2.34 ou mais nova. Alvos: Ubuntu 22.04, Debian 12, Fedora atual, derivado do RHEL 9.
- Os instaladores usam os artefatos `cli-*` e `gui-*` do CI, sem recompilar. `.pdb` e `.dbg` ficam de fora.
- nfpm 2.49.2, `nfpm_2.49.2_amd64.deb`, SHA-256 `e0bdebb4da741c4aa36a807543769fef350f0c9c444e4838b57477162af75456`.
- Sem assinatura digital.
- Push, PR, merge e tag: só com o ok do usuário. Todo PR aberto recebe Auto-fix.
- `test-setup.ps1` altera a máquina: roda no CI, ou aqui só com o ok do usuário.

## Review Focus

- PATH que termina em `;` ou contém `%SystemRoot%`: instalar e desinstalar devolve o valor idêntico, byte a byte (Tarefa 2).
- `bin\` já no PATH com outra caixa ou `\` no fim: não duplica (Tarefa 2).
- Atualizar com a GUI aberta, talvez comprimindo: o instalador não a encerra à força (Tarefas 1 e 2).
- De `1.0.0-rc.1` para `1.0.0` no Linux: conta como atualização (Tarefa 3).
- Linux mínimo, sem ICU e sem fontes instaladas: a GUI abre (Tarefas 1 e 3).

---

### Task 1: GUI pronta para ser instalada

**Files:**
- Modify: `src/Turbozip.Gui/Turbozip.Gui.csproj`, `src/Turbozip.Gui/Program.cs`
- Create: `installer/turbozip.png`

**Interfaces:**
- Produces: mutex nomeado `TurboZip.Gui` (sessão do usuário), mantido enquanto a GUI está aberta; `installer/turbozip.png`, 256×256.

- [ ] **Step 1: Ver a falha.** Publicar a GUI, abri-la e tentar abrir o mutex:

```powershell
$env:PATH += ";C:\Program Files (x86)\Microsoft Visual Studio\Installer"
dotnet publish src/Turbozip.Gui -c Release -r win-x64 -o artifacts/gui
$p = Start-Process artifacts/gui/turbozip-gui.exe -PassThru; Start-Sleep 3
[Threading.Mutex]::OpenExisting('TurboZip.Gui').Dispose(); Stop-Process -Id $p.Id
```
Expected: FAIL, `WaitHandleCannotBeOpenedException`.

- [ ] **Step 2: Implementar.** No csproj, `<InvariantGlobalization>true</InvariantGlobalization>`, com um comentário: sem isso os pacotes Linux dependeriam da ICU. Em `Main`, só no Windows, um `using var` com `new Mutex(false, "TurboZip.Gui")` que dure até a GUI fechar, com um comentário: o instalador o usa para saber que ela está aberta.
- [ ] **Step 3: Extrair o ícone.** Copiar a entrada de 256 px (largura 0 no diretório do ICO, já em PNG) de `src/Turbozip.Gui/Assets/turbozip.ico` para `installer/turbozip.png`. Conferir a assinatura PNG e a dimensão 256×256.
- [ ] **Step 4: Verificar.** Repetir o Step 1: o mutex abre sem erro. `dotnet test tests/Turbozip.Gui.Tests -c Release`: tudo passa.
- [ ] **Step 5: Commit** `feat(gui): invariant globalization and a mutex for the installer`.

---

### Task 2: Instalador do Windows

**Files:**
- Create: `installer/turbozip.iss`, `installer/build-setup.ps1`, `installer/test-setup.ps1`
- Modify: `.github/workflows/release.yml`

**Interfaces:**
- Consumes: mutex `TurboZip.Gui`; artefatos `cli-win-x64` (só `turbozip.exe`) e `gui-win-x64` (pasta inteira).
- Produces: `build-setup.ps1 -Version <v> -Cli <pasta> -Gui <pasta> -Out <pasta>`, que gera `<Out>/turbozip-<v>-win-x64-setup.exe`; `test-setup.ps1 -Setup <arquivo> -Version <v>`; artefato `setup` no workflow.

- [ ] **Step 1: Escrever `test-setup.ps1`.** Falha na primeira verificação que não passar. Recusa-se a rodar sem `$env:CI`, a menos que receba `-Force`. Guarda o PATH de `HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Environment` cru (`DoNotExpandEnvironmentNames`) e seu tipo, e o restaura num `finally`. Setup e desinstalador rodam com `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART`. Verificações, em ordem:

| # | Situação | Esperado |
|---|---|---|
| 1 | Instalar, com o PATH original terminado em `;` e contendo `%SystemRoot%` | código 0; PATH = original + `C:\Program Files\Turbozip\bin;`; tipo `ExpandString` |
| 2 | Processo novo com o PATH lido do registro | `turbozip --version` começa com `<v>` |
| 3 | Atalhos nas pastas comuns da área de trabalho e do menu Iniciar | os dois existem e apontam para `turbozip-gui.exe` |
| 4 | Abrir a GUI instalada e esperar 5 s | continua aberta |
| 5 | Instalar de novo com a GUI aberta | código diferente de 0; a GUI continua aberta |
| 6 | Fechar a GUI, trocar a entrada por `c:\program files\turbozip\BIN\` e instalar de novo | código 0; uma só entrada; um só registro em `Uninstall` |
| 7 | Desinstalar | PATH idêntico ao do caso 1 antes de instalar; pasta, atalhos e registro em `Uninstall` não existem |
| 8 | Instalar e desinstalar com o PATH sem `;` no fim | PATH idêntico ao de antes |

- [ ] **Step 2: Escrever `turbozip.iss`.** Recebe `/DAppVersion`, `/DCliDir`, `/DGuiDir`. Valores:
  - `AppId={{8E0B6C1D-4A57-4F0E-9C53-2B7D1A6F3E94}`, `AppName=TurboZip`, `DefaultDirName={autopf}\Turbozip`, `DisableDirPage=yes`, `PrivilegesRequired=admin`, `ArchitecturesAllowed` e `ArchitecturesInstallIn64BitMode` = `x64compatible`.
  - `ChangesEnvironment=yes`, `AppMutex=TurboZip.Gui`, `ShowLanguageDialog=no`, `LicenseFile` com o `LICENSE` da raiz, `SetupIconFile` com o `.ico` da GUI, `UninstallDisplayIcon` com a GUI instalada.
  - `VersionInfoVersion` só com a parte numérica: `1.0.0-rc.1` vira `1.0.0`.
  - Idiomas: `compiler:Default.isl` primeiro e `compiler:Languages\BrazilianPortuguese.isl`.
  - `turbozip.exe` em `{app}\bin`; a GUI em `{app}`, com `Excludes: "*.pdb"`.
  - Atalhos `TurboZip` em `{commonprograms}` e, com a tarefa `desktopicon` (marcada), em `{commondesktop}`.
- [ ] **Step 3: PATH na seção `[Code]`.** Comparação de entradas sem diferenciar maiúsculas e ignorando `\` no fim.
  - Adicionar (`ssPostInstall`): se já houver a entrada, nada. Se o PATH termina em `;`, acrescenta `<bin>;`; senão, `;<bin>`.
  - Remover (`usPostUninstall`): tira a entrada junto com o `;` seguinte; se for a última, junto com o anterior.
  - Se a leitura do PATH falhar, não escreve nada e registra no log. Sempre grava com `RegWriteExpandStringValue`.
- [ ] **Step 4: Escrever `build-setup.ps1`.** Procura `ISCC.exe` em `%ProgramFiles(x86)%\Inno Setup 6` e `%LOCALAPPDATA%\Programs\Inno Setup 6`; sem ele, o erro diz `winget install JRSoftware.InnoSetup`. Falha se o `ISCC` falhar.
- [ ] **Step 5: Gerar aqui.** `installer/build-setup.ps1 -Version 0.1.1-rc.1 -Cli artifacts/cli -Gui artifacts/gui -Out artifacts/setup`. Expected: o `setup.exe` existe e `ISCC` não emite avisos.
- [ ] **Step 6: Job `setup` no `release.yml`.** `windows-latest`, `needs: [version, ci]`: baixa os dois artefatos, roda `build-setup.ps1` e `test-setup.ps1` e envia o artefato `setup`. Acrescentar `installer/**` aos `paths` de `pull_request`.
- [ ] **Step 7: Commit** `feat(installer): Windows setup`.

---

### Task 3: Pacotes do Linux

**Files:**
- Create: `installer/nfpm.yaml`, `installer/turbozip.desktop`, `installer/test-packages.sh`
- Modify: `.github/workflows/release.yml`

**Interfaces:**
- Consumes: `installer/turbozip.png`; artefatos `cli-linux-x64` e `gui-linux-x64`, que chegam sem o bit de execução.
- Produces: `nfpm.yaml` lê `VERSION`, `CLI_DIR` e `GUI_DIR`; `test-packages.sh <pasta com .deb e .rpm> <versão>`; artefato `packages` no workflow.

- [ ] **Step 1: Escrever `test-packages.sh`.** Roda em paralelo um contêiner para cada imagem: `ubuntu:22.04`, `debian:12`, `fedora:latest`, `rockylinux:9`. Mostra a saída de cada um e falha se qualquer um falhar. Em cada contêiner:
  1. Instala com `apt-get install -y ./x.deb` ou `dnf install -y ./x.rpm`.
  2. `turbozip --version` começa com `<versão>`.
  3. Antes de instalar o Xvfb, que esconderia uma dependência esquecida: `ldconfig -p` lista `libX11.so.6`, `libICE.so.6`, `libSM.so.6`, `libXext.so.6`, `libXi.so.6`, `libXrandr.so.2`, `libXcursor.so.1` e `libfontconfig.so.1`, e não há `libicuuc`, a menos que a imagem já a trouxesse.
  4. `desktop-file-validate /usr/share/applications/turbozip.desktop` passa.
  5. `xvfb-run -a timeout 8 turbozip-gui` termina com 124: continuava aberta.
  6. Remove o pacote: `/usr/bin/turbozip`, `/usr/bin/turbozip-gui`, `/usr/lib/turbozip` e o `.desktop` não existem.

  No Ubuntu, também: `dpkg --compare-versions "$(dpkg-deb -f x.deb Version)" lt <versão sem sufixo>` quando a versão tem sufixo.
- [ ] **Step 2: Escrever `nfpm.yaml` e o `.desktop`.**
  - `name: turbozip`, `arch: amd64`, `version: ${VERSION}`, `version_schema: semver`, `license: MIT`, `maintainer: TurboZip maintainers`, `homepage` com o repositório.
  - Conteúdo, com `expand: true` onde há variável: CLI em `/usr/bin/turbozip` (0755); `turbozip-gui` (0755) e `*.so` (0644) em `/usr/lib/turbozip/`; link `/usr/bin/turbozip-gui` → `/usr/lib/turbozip/turbozip-gui`; `.desktop`; ícone em `/usr/share/icons/hicolor/256x256/apps/turbozip.png`; `LICENSE` em `/usr/share/doc/turbozip/copyright`.
  - Dependências do deb: `libc6 (>= 2.34)`, `libfontconfig1`, `libx11-6`, `libice6`, `libsm6`, `libxext6`, `libxi6`, `libxrandr2`, `libxcursor1`; recomenda `libgl1`.
  - Dependências do rpm, pelo nome da biblioteca, que é igual entre as distros: `libc.so.6(GLIBC_2.34)(64bit)` e `<lib>()(64bit)` para as oito do Step 1.
  - `.desktop`: `Name=TurboZip`, `Comment=Compress and extract ZIP files`, `Exec=turbozip-gui`, `Icon=turbozip`, `Categories=Utility;Archiving;Compression;`, `Terminal=false`. Sem `MimeType`: a GUI ainda não lê argumentos.
- [ ] **Step 3: Job `packages` no `release.yml`.** `ubuntu-22.04`, `needs: [version, ci]`: baixa o nfpm e confere o SHA-256 antes de instalar; baixa os artefatos; `nfpm package -f installer/nfpm.yaml -p deb -t <arquivo>` e o mesmo para rpm; roda o teste; envia o artefato `packages`.
- [ ] **Step 4: Verificar aqui, se o Docker estiver aberto.** Com os binários da v0.1.0, o teste deve falhar ao abrir a GUI no Debian, por falta da ICU: prova que ele detecta o problema. O resultado verde vem do CI, com os binários da Tarefa 1.
- [ ] **Step 5: Commit** `feat(installer): deb and rpm packages`.

---

### Task 4: Release e documentação

**Files:**
- Modify: `.github/workflows/release.yml` (job `release`), `README.md`

**Interfaces:**
- Consumes: artefatos `setup` e `packages`.

- [ ] **Step 1: Juntar os arquivos.** O job `release` passa a ter `needs: [version, ci, setup, packages]` e copia `in/setup/*` e `in/packages/*` para `dist/` antes do `SHA256SUMS`. Conferir no próprio passo que `dist/` tem exatamente 9 arquivos: os 5 atuais, os 3 instaladores e o `SHA256SUMS`.
- [ ] **Step 2: README, seção "Download".** Instaladores primeiro, com um comando por sistema: abrir o `setup.exe`; `sudo apt install ./turbozip-<versão>-linux-x64.deb`; `sudo dnf install ./turbozip-<versão>-linux-x64.rpm`. Dizer:
  - o que é instalado, e que terminais abertos precisam ser reabertos no Windows;
  - versões mínimas do Linux;
  - o aviso "O Windows protegeu o computador" aparece porque o instalador não é assinado: conferir o SHA-256 e usar "Mais informações" > "Executar assim mesmo".

  Os `.zip` e `.tar.gz` continuam documentados como opção sem instalação.
- [ ] **Step 3: README, seção "Desenvolvimento".** Compilar aqui: Build Tools com C++ e Inno Setup 6, com os comandos `winget`; a pasta `C:\Program Files (x86)\Microsoft Visual Studio\Installer` no PATH, sem a qual o Native AOT falha com `'vswhere.exe' is not recognized`; os comandos das Tarefas 1 e 2. Pacotes Linux: baixar os binários do CI com `gh run download` e usar a imagem Docker `goreleaser/nfpm:v2.49.2`.
- [ ] **Step 4: Commit** `docs: installers`.
- [ ] **Step 5: PR, com o ok do usuário.** Push, PR para `main` e Auto-fix. Expected: o workflow Release roda inteiro sem publicar; `setup`, `packages` e `release` verdes.
- [ ] **Step 6: Teste manual.** O usuário baixa o artefato `setup` do PR, instala no Windows dele e confere o assistente em português, o atalho e `turbozip --version` num terminal novo.
