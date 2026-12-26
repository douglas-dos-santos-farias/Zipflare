# Menu de contexto e associação do Turbozip: plano de implementação

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** compactar e extrair pelo botão direito no Explorer, abrir `.zip` com dois cliques e tornar o TurboZip o programa padrão, no Windows e no Linux.

**Architecture:** a GUI passa a receber um pedido pela linha de comando e o executa com as páginas atuais. Uma DLL pequena em C++ mostra o submenu e só inicia a GUI. O instalador registra a DLL e a associação.

**Tech Stack:** .NET 10, Avalonia 12, C++17 com WRL (sem dependências), Inno Setup 6, nfpm.

**Spec:** `docs/superpowers/specs/2026-12-25-turbozip-installers-design.md` (seções 5, 7, 8 e 9)

**Já validado (protótipo descartado):** `ExplorerCommandHandler` sem pacote gera um submenu no menu clássico do Windows 11, e uma única chamada recebe a seleção inteira. O `IContextMenu` de reserva não é necessário. O teste usou `CDefFolderMenu_Create2` com chaves de um hive privado (`RegLoadAppKey`) e `RegOverridePredefKey(HKEY_CLASSES_ROOT)` só no processo, sem tocar no registro da máquina; o callback precisa devolver `S_OK` para `DFM_MERGECONTEXTMENU`.

## Global Constraints

- Nome mostrado: `TurboZip`. Menu em português quando o Windows está em português; senão, em inglês. GUI em inglês, conforme o `CLAUDE.md`.
- Textos do menu: `Adicionar ao arquivo...` / `Add to archive...`; `Compactar para "<nome>"` / `Compress to "<nome>"`; `Abrir` / `Open`; `Extrair arquivos...` / `Extract files...`; `Extrair aqui` / `Extract here`; `Extrair para "<nome>\"` / `Extract to "<nome>\"`.
- A DLL não abre nem lê os arquivos selecionados, e nenhuma exceção sai dela.
- Nada é sobrescrito sem escolha explícita. O padrão atual de `.zip` não muda ao instalar.
- Só `.zip` é associado, nunca `.001`. Os `.zip` e `.tar.gz` da release não mudam.
- CLSID `{B9C5E1A7-2F64-4D3B-8E0A-61D7C3F4A925}`; tipo `TurboZip.zip`; nome em `RegisteredApplications`: `TurboZip`.
- Push, PR, merge e tag: só com o ok do usuário. Todo PR aberto recebe Auto-fix.

## Review Focus

- Mais de 15 arquivos selecionados: o Windows esconde itens comuns nesse caso; o submenu continua (Tarefa 3).
- `&` ou nome muito longo: o texto do menu mostra o nome certo, encurtado no meio (Tarefa 3).
- `turbozip-gui --add meu-arquivo.txt` chamado à mão: a GUI não apaga um arquivo que não foi criado pelo menu (Tarefa 1).
- Botão direito no `.zip.002`: abre e extrai o conjunto pelo `.001` (Tarefas 1 e 3).
- Atualizar com o Explorer usando a DLL: a versão nova entra sem pedir reinicialização (Tarefa 4).

---

### Task 1: Pedidos pela linha de comando da GUI

**Files:**
- Create: `src/Turbozip.Gui/StartRequest.cs`, `tests/Turbozip.Gui.Tests/StartRequestTests.cs`
- Modify: `src/Turbozip.Gui/App.axaml.cs`, `Views/MainWindow.axaml.cs`, `ViewModels/MainViewModel.cs`
- Test: `tests/Turbozip.Gui.Tests/MainViewModelTests.cs`

**Interfaces:**
- Produces:

| Argumentos | Ação |
|---|---|
| (nenhum) | tela inicial |
| `<caminho>...` | como arquivos arrastados |
| `--add <lista>` | página de compressão com os arquivos |
| `--compress <lista> <saída>` | comprime na hora |
| `--extract <zip>` | pede a pasta e extrai |
| `--extract-here <zip>` | extrai na pasta do `.zip` |
| `--extract-to <zip>` | extrai na pasta sugerida |

  - `<lista>`: UTF-8, um caminho por linha. É apagada após a leitura só se estiver na pasta temporária e se chamar `turbozip-*.list`.
  - `enum StartAction { None, Open, Add, Compress, Extract, ExtractHere, ExtractTo }`
  - `record StartRequest(StartAction Action, IReadOnlyList<string> Paths, string? Output = null, string? Error = null)` com `static StartRequest Parse(IReadOnlyList<string> args)`
  - `Task MainViewModel.StartAsync(StartRequest request)`

- [ ] **Step 1: Testes de `Parse`.** Cada linha da tabela; caminhos relativos viram absolutos; lista com acentos e espaços; lista em `%TEMP%\turbozip-x.list` some; `notas.txt` em outra pasta continua; opção desconhecida, argumento faltando ou lista inexistente resulta em `Action = None` e `Error` preenchido, sem exceção.
- [ ] **Step 2: Testes de `StartAsync`**, com `FakeDialogs` e arquivos reais:
  - `Add` com um `.zip` vai para `CompressViewModel`, e não para o arquivo aberto.
  - `Compress` termina com o `.zip` no caminho pedido e a página `OperationViewModel` em `Succeeded`.
  - `Compress` com a saída existente: `Questions` tem uma pergunta; recusada, o arquivo não muda e a página é `CompressViewModel`.
  - `ExtractHere` grava na pasta do `.zip`; `ExtractTo`, na sugerida; com `.zip.002`, ambos extraem o conjunto.
  - `ExtractHere` com um arquivo de mesmo nome: `Failed`, conteúdo intacto; ao fechar, volta para `ArchiveViewModel` com o mesmo destino.
  - `Extract` com a escolha da pasta cancelada: fica em `ArchiveViewModel`, nada extraído.
  - `.zip` com senha: a senha é pedida e a extração termina.
  - Caminho que não existe: `ErrorMessage` diz qual; os outros caminhos seguem.
- [ ] **Step 3:** Rodar `dotnet test tests/Turbozip.Gui.Tests -c Release`. Expected: não compila.
- [ ] **Step 4: Implementar.** Reaproveitar `Compress`, `OpenAsync`, `CompressCommand` e `ExtractAllCommand`. `App` passa `desktop.Args` à `MainWindow`, que chama `StartAsync` uma vez, no evento `Opened`: os diálogos precisam da janela visível.
- [ ] **Step 5:** Rodar de novo. Expected: tudo passa.
- [ ] **Step 6: Commit** `feat(gui): requests from the command line`.

---

### Task 2: "Make default for .zip"

**Files:**
- Create: `src/Turbozip.Gui/Services/DefaultApp.cs`
- Modify: `ViewModels/MainViewModel.cs`, `Views/StartView.axaml`, `Views/MainWindow.axaml(.cs)`
- Test: `tests/Turbozip.Gui.Tests/{MainViewModelTests,ViewTests}.cs`

**Interfaces:**
- Produces: `interface IDefaultApp { bool IsAvailable { get; } Task<string> MakeDefaultAsync(); }`, que devolve o aviso a mostrar ou lança `IOException`; `MainViewModel(Engine, IDialogs, IDefaultApp)`; `bool CanMakeDefault`; `MakeDefaultCommand`; `string? Notice`.

- [ ] **Step 1: Testes.** Botão visível só com `IsAvailable`; o aviso aparece em `Notice`; uma falha aparece em `ErrorMessage`; `Notice` some ao trocar de página. Nas duas larguras de janela, a tela inicial com o quarto botão não corta nem sobrepõe nada.
- [ ] **Step 2:** Rodar. Expected: FAIL.
- [ ] **Step 3: Implementar.**
  - Windows: disponível se `HKLM\SOFTWARE\RegisteredApplications` tem `TurboZip`. Abre `ms-settings:defaultapps?registeredAppMachine=TurboZip`. Aviso: `In Settings, choose TurboZip for .zip files.`
  - Linux: disponível se existe `/usr/share/applications/turbozip.desktop`. Roda `xdg-mime default turbozip.desktop application/zip` e confere com `xdg-mime query default application/zip`. Aviso: `TurboZip now opens .zip files.` Sem `xdg-mime`: `xdg-mime was not found. Install xdg-utils and try again.`
  - Botão discreto (`ghost`), depois de "Open archive"; o aviso usa o mesmo lugar das mensagens atuais e é anunciado a leitores de tela.
- [ ] **Step 4:** Rodar. Expected: tudo passa. Gerar as imagens da tela inicial nos dois temas, em 1000×660 e 880×600, e olhar cada uma.
- [ ] **Step 5: Commit** `feat(gui): make TurboZip the default for .zip`.

---

### Task 3: DLL do menu

**Files:**
- Create: `src/Turbozip.Shell/{menu.cpp,turbozip-shell.def,turbozip-shell.rc}`, `tests/Turbozip.Shell.Tests/{menu-tests.cpp,recorder.cpp}`, `installer/build-shell.ps1`
- Modify: `.github/workflows/ci.yml`

**Interfaces:**
- Consumes: os argumentos da Tarefa 1; `turbozip-gui.exe` na mesma pasta da DLL.
- Produces: `turbozip-shell.dll` com `DllGetClassObject` e `DllCanUnloadNow`; `build-shell.ps1 -Out <pasta> [-Test]`; artefato `shell-win-x64`.

- [ ] **Step 1: `build-shell.ps1`.** Acha o Visual Studio com o `vswhere.exe` em `%ProgramFiles(x86)%\Microsoft Visual Studio\Installer`, compila com `/W4 /WX /MT /utf-8 /guard:cf`. Com `-Test`, compila e roda os testes.
- [ ] **Step 2: Testes**, com a técnica do protótipo. `recorder.cpp` vira o `turbozip-gui.exe` da pasta de teste e grava os argumentos e o conteúdo da lista. O idioma é forçado por uma variável de ambiente lida só quando a DLL é compilada para teste.

| Seleção | Esperado |
|---|---|
| `um.txt` | dois itens; `Compactar para "um.zip"`; `--compress` com saída `<pasta>\um.zip` |
| pasta `fotos.2026` | `"fotos.2026.zip"` |
| 40 arquivos, com espaços e acentos | submenu presente; uma só chamada; lista com os 40, na ordem |
| `a&b.txt` | texto com `a&&b.zip`; saída com `a&b.zip` |
| nome de 120 letras | nome encurtado no meio, até 40 caracteres, com `.zip` no fim |
| `x.zip` | quatro itens; `Extrair para "x\"`; cada um chama sua opção |
| `x.zip.002` | quatro itens; `Extrair para "x\"` |
| `x.zip` e `y.txt` | dois itens; saída `x-archive.zip`, a regra da GUI |
| `um.txt` e `um.zip` | saída `um-archive.zip` |
| pasta `x.zip` | dois itens de compressão |
| item sem caminho no disco | submenu oculto |
| idioma inglês | os textos em inglês |

- [ ] **Step 3:** Rodar `installer/build-shell.ps1 -Out artifacts/shell -Test`. Expected: FAIL.
- [ ] **Step 4: Implementar.** Um comando raiz (`ECF_HASSUBCOMMANDS`) e os filhos. O nome segue `CompressViewModel.Suggest` e `AddPaths`; o da pasta, `ArchiveViewModel`. A lista vai para `%TEMP%\turbozip-<guid>.list`; se a GUI não iniciar, a DLL apaga a lista e devolve o erro. `AllowSetForegroundWindow` para a janela abrir na frente. Todo método exportado captura exceções e devolve `HRESULT`.
- [ ] **Step 5:** Rodar de novo. Expected: tudo passa.
- [ ] **Step 6:** No `ci.yml`, só no Windows: compilar, testar e enviar o artefato.
- [ ] **Step 7: Commit** `feat(shell): context menu`.

---

### Task 4: Registro pelos instaladores e documentação

**Files:**
- Modify: `installer/{turbozip.iss,build-setup.ps1,test-setup.ps1,turbozip.desktop,nfpm.yaml,test-packages.sh}`, `.github/workflows/release.yml`, `README.md`

**Interfaces:**
- Consumes: artefato `shell-win-x64`; `build-setup.ps1` ganha `-Shell <pasta>`.

- [ ] **Step 1: Ampliar `test-setup.ps1`.** Depois de instalar:
  - `Shell.Application` lista o verbo `TurboZip` para um `.txt`, uma pasta e um `.zip` (é o menu clássico real, com o registro real);
  - `TurboZip.zip` abre com `"<gui>" "%1"`; `RegisteredApplications` aponta para `Capabilities`, que associa `.zip`; o valor padrão de `HKLM\SOFTWARE\Classes\.zip` é o de antes;
  - com a DLL carregada por outro processo, instalar de novo devolve 0 e a DLL na pasta é a nova.

  Depois de desinstalar: nenhuma dessas chaves existe, e `.zip` está como antes.
- [ ] **Step 2: `turbozip.iss`.**
  - `ChangesAssociations=yes`. Tarefa `contextmenu`, marcada: CLSID com `InprocServer32` e `ThreadingModel=Apartment`; `*\shell\TurboZip` e `Directory\shell\TurboZip` com `ExplorerCommandHandler`, `MUIVerb`, `Icon` e `MultiSelectModel=Player`.
  - `TurboZip.zip` (descrição, `DefaultIcon`, `shell\open\command`), `.zip\OpenWithProgids`, `SOFTWARE\Turbozip\Capabilities` e `RegisteredApplications`. Tudo sai na desinstalação.
  - Última tela: opção desmarcada que abre a mesma página das Configurações da Tarefa 2, na conta original, ausente em modo silencioso. Texto: `Escolher o TurboZip para arquivos .zip (abre as Configurações)` / `Choose TurboZip for .zip files (opens Settings)`.
  - DLL em uso: antes de copiar, renomear a antiga e agendar sua remoção para a próxima reinicialização, sem pedir para reiniciar. Na desinstalação, `uninsrestartdelete`.
- [ ] **Step 3: Linux.** `.desktop`: `Exec=turbozip-gui %F` e `MimeType=application/zip;`. `nfpm.yaml` recomenda `xdg-utils`. `test-packages.sh`: com um usuário comum, `xdg-mime query default application/zip` não muda ao instalar quando já há outro padrão; depois de `xdg-mime default`, responde `turbozip.desktop`; `turbozip-gui <arquivo.zip>` fica aberta.
- [ ] **Step 4: `release.yml`.** O job `setup` passa `-Shell`. Acrescentar `src/Turbozip.Shell/**` aos `paths`.
- [ ] **Step 5: README.** O menu e onde ele fica no Windows 11 ("Mostrar mais opções" ou Shift+F10), como tornar o TurboZip o padrão nos dois sistemas, os argumentos da GUI e como gerar a DLL.
- [ ] **Step 6:** Gerar o `setup.exe` aqui e rodar todos os testes. Expected: tudo passa. Commit `feat(installer): context menu and file association`.
- [ ] **Step 7: PR, com o ok do usuário.** Auto-fix ligado; todos os workflows verdes.
- [ ] **Step 8: Teste manual no Windows 11 do usuário.** Menu em "Mostrar mais opções", com um e com vários arquivos; compactar; extrair aqui; tornar padrão; dois cliques; desinstalar e abrir um `.zip`.
