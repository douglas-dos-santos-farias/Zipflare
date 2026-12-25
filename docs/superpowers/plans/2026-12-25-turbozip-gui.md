# Turbozip GUI Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** App Avalonia (Windows e Linux), de uma janela, que comprime por arrastar e soltar, abre um ZIP, lista e extrai tudo ou a seleção, com progresso, velocidade, tempo restante e cancelamento.

**Architecture:** `Turbozip.Gui` chama os casos de uso no mesmo processo e monta a infraestrutura num único ponto (`Engine.Create`). MVVM: uma página por vez em `MainViewModel.Page` (início, compressão, arquivo aberto, operação). ViewModels não dependem de janela; o que precisa dela passa por `IDialogs`.

**Tech Stack:** .NET 10, Avalonia 12.2.2 (`Avalonia`, `Avalonia.Desktop`, `Avalonia.Themes.Fluent`, `Avalonia.Fonts.Inter`), `CommunityToolkit.Mvvm` 8.4.2, Native AOT. Testes: `xunit.v3` 3.2.2, `Avalonia.Headless.XUnit` 12.2.2.

**Spec:** `docs/superpowers/specs/2026-12-23-turbozip-design.md` (seções 8, 11, 12)

**Desenho aprovado das telas:** https://claude.ai/artifact/NjAC5DPJAFRr4Tbt37o4Ew (seis telas, 880×600). Os textos e a disposição de lá valem; este plano só repete o que decide comportamento, e onde um formato daqui diferir do desenho (os tamanhos repetem a unidade), vale o plano. Os dados das telas são de exemplo.

## Global Constraints

- Partir da `origin/main` (`1a2bbc1` ou posterior), numa branch `feat/gui`.
- `net10.0`, `Nullable`, `TreatWarningsAsErrors`, `PublishAot`. Código, identificadores e **interface em inglês**.
- Pacotes de produção novos: só os de Avalonia acima e `CommunityToolkit.Mvvm`. Sem mediator, mapeamento ou contêiner de DI.
- Bindings compilados (padrão do Avalonia 12): todo `DataTemplate` e view tem `x:DataType`. Nada de `ReflectionBinding`.
- Nível padrão 6. Senha digitada duas vezes para comprimir.
- Volumes: nenhum, 100 MiB, 700 MiB, 4 GiB. Destino existente na extração: erro por padrão, sobrescrever ou pular.
- Mensagens de erro e aviso do motor são mostradas como vêm.
- Fora do escopo: botão Test, opções de threads e bloco, preferências salvas, tradução, integração com o Explorer, instalador, release.
- Não rodar benchmark nem teste pesado (`TURBOZIP_LARGE_TESTS`) sem avisar o usuário e esperar. A máquina local não tem o linker C++: AOT só se valida no CI.
- TDD. Um commit por task, no mínimo. Push e merge só com o ok do usuário.

## Review Focus

1. Arrastar uma parte posterior (`x.zip.002`): abre o conjunto pelo `.001`, não comprime a parte. (Task 5)
2. Fechar a janela durante uma operação: cancela, espera e não sobra `.tmp`. (Task 5)
3. Destino da compressão já existe, inclusive como `.zip.001`: pergunta antes de substituir; "não" preserva o arquivo. (Task 3)
4. Exceção que não é `TurbozipException` numa operação: vira tela de falha, o app não cai. (Task 2)
5. Arquivo com 70.000 entradas: a lista virtualiza e a abertura não roda na thread da interface. (Task 6)

## File Structure

```
src/Turbozip.Gui/
  Turbozip.Gui.csproj  Program.cs  App.axaml(.cs)  Engine.cs  Format.cs
  ViewModels/  MainViewModel, CompressViewModel, ArchiveViewModel, OperationViewModel
  Views/       MainWindow, StartView, CompressView, ArchiveView, OperationView, PromptWindow (.axaml + .cs)
  Controls/    BlockGrid.cs
  Services/    IDialogs.cs, WindowDialogs.cs
tests/Turbozip.Gui.Tests/
  TestApp.cs  FakeDialogs.cs  TempDir.cs  *Tests.cs
```

Os testes de ViewModel usam `Engine.Create()` com arquivos reais em pasta temporária: não há fakes do motor.

---

### Task 1: Projeto, janela vazia e CI

**Files:**
- Create: `src/Turbozip.Gui/{Turbozip.Gui.csproj,Program.cs,App.axaml,App.axaml.cs,Views/MainWindow.axaml,Views/MainWindow.axaml.cs}`, `tests/Turbozip.Gui.Tests/{Turbozip.Gui.Tests.csproj,TestApp.cs,WindowTests.cs}`
- Modify: `Turbozip.slnx`, `.github/workflows/ci.yml`

**Interfaces:**
- Produces: `public partial class App : Application`; `public partial class MainWindow : Window`; assembly do app `turbozip-gui`.

O csproj: `OutputType` `WinExe`, `AssemblyName` `turbozip-gui`, `PublishAot` `true`, referência a `Turbozip.Infrastructure`. O projeto de teste: `OutputType` `Exe` (exigência do xunit.v3), `xunit.v3`, `xunit.runner.visualstudio` 3.1.4, `Microsoft.NET.Test.Sdk` 17.14.1, `Avalonia.Headless.XUnit`.

- [ ] **Step 1:** Criar os dois projetos, incluir no `.slnx`, e escrever o teste:

```csharp
[assembly: AvaloniaTestApplication(typeof(TestApp))]

[AvaloniaFact]
public void MainWindow_Opens()
{
    var window = new MainWindow();
    window.Show();
    Assert.Equal("TurboZip", window.Title);
    Assert.Equal((880d, 600d), (window.Width, window.Height));
}
```

`TestApp.BuildAvaloniaApp()` devolve `AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions())`.

- [ ] **Step 2:** `dotnet test tests/Turbozip.Gui.Tests`. Expected: FAIL (não compila).
- [ ] **Step 3:** Implementar. `Program.Main` com `[STAThread]`, `UsePlatformDetect().WithInterFont().StartWithClassicDesktopLifetime(args)`; `App` com `FluentTheme` e `RequestedThemeVariant="Default"`; janela 880×600, mínimo 720×520, barra de título nativa.
- [ ] **Step 4:** `dotnet test tests/Turbozip.Gui.Tests` passa; `dotnet build -c Release` sem avisos.
- [ ] **Step 5:** No job `build` do `ci.yml`, depois da CLI:
  - `dotnet publish src/Turbozip.Gui -c Release -r ${{ matrix.rid }} -o publish-gui`
  - só no Windows, teste de fumaça do AOT (`shell: pwsh`): `Start-Process publish-gui/turbozip-gui.exe -PassThru`, esperar 5 s, falhar se `$p.HasExited`, senão `Stop-Process -Id $p.Id`.
  - `upload-artifact` `gui-${{ matrix.rid }}` com a pasta `publish-gui/` inteira (há bibliotecas nativas ao lado do executável).
- [ ] **Step 6:** Commit `feat(gui): empty window, headless tests and CI publish`.

### Task 2: Formatação e operação em andamento

**Files:**
- Create: `src/Turbozip.Gui/{Format.cs,ViewModels/OperationViewModel.cs}`, `tests/Turbozip.Gui.Tests/{FormatTests.cs,OperationViewModelTests.cs}`

**Interfaces:**
- Consumes: `ProgressInfo(long ProcessedBytes, long TotalBytes, string CurrentEntry)`, `TurbozipException`, `ErrorCode`.
- Produces:

```csharp
public static class Format
{
    public static string Size(long bytes);          // "0 B", "48 KiB", "812 MiB", "61.3 GiB"
    public static string Duration(TimeSpan time);   // "48 s", "4 min 48 s", "2 h 05 min"
}

public delegate Task Operation(IProgress<ProgressInfo> progress, Action<string> warn, CancellationToken ct);
public enum OperationState { Running, Succeeded, Failed, Cancelled }

public sealed partial class OperationViewModel : ObservableObject
{
    public OperationViewModel(string runningTitle, string doneTitle, Operation operation, TimeProvider? time = null);
    public Task RunAsync();          // nunca lança
    public Task Completion { get; }  // completa quando RunAsync termina
    public void Cancel();            // também CancelCommand
    public void Refresh();           // copia o último progresso e os avisos para as propriedades
    public event Action? Closed;     // disparado por CloseCommand
    // Title, State, Fraction (0..1), Percent ("42%"), Processed ("84.0 GiB of 200.0 GiB"),
    // Speed ("412 MiB/s"), TimeLeft, CurrentEntry, Summary, ErrorMessage, ObservableCollection<string> Warnings
}
```

`Report` só guarda o último valor (campo `volatile`) e `warn` só enfileira (`ConcurrentQueue`): quem atualiza a tela é `Refresh`, chamado por um `DispatcherTimer` de 100 ms na view. Assim o motor não inunda a thread da interface. `RunAsync` executa a operação em `Task.Run` (a varredura de entradas é síncrona) e chama `Refresh` ao terminar.

- [ ] **Step 1:** Testes:
  - `Size_Formats`: 0 → `0 B`, 1023 → `1023 B`, 49152 → `48 KiB`, 812L<<20 → `812 MiB`, 200L<<30 → `200.0 GiB`. Sempre `InvariantCulture`.
  - `Duration_Formats`: 48 s, 288 s → `4 min 48 s`, 7500 s → `2 h 05 min`.
  - `Refresh_ComputesSpeedAndTimeLeft` com um `TimeProvider` falso (subclasse que sobrescreve `GetTimestamp` e `TimestampFrequency`): primeiro relato `(0, 400 MiB)`, avança 2 s, relata 100 MiB → `25%`, `50 MiB/s`, `6 s`. Antes de 1 s: `TimeLeft` = `Estimating…`.
  - `Success_SetsDoneTitleAndSummary`: `State == Succeeded`, `Percent == "100%"`, `Summary` = `400 MiB in 8 s, at 50 MiB/s on average.`
  - `TurbozipException_ShowsItsMessage`: `Failed`, `ErrorMessage` igual à da exceção, `Title == "Operation failed"`.
  - `UnexpectedException_Fails_WithoutThrowing`: operação lança `InvalidOperationException("boom")` → `RunAsync` completa, `Failed`, `ErrorMessage == "boom"`.
  - `Cancel_EndsAsCancelled`: operação em `Task.Delay(Timeout.Infinite, ct)` → `Cancelled`, `Title == "Cancelled"`.
  - `Warnings_ArriveOnRefresh` e `TotalZero_IsDoneAt100`.
- [ ] **Step 2:** Rodar. Expected: FAIL.
- [ ] **Step 3:** Implementar.
- [ ] **Step 4:** Passam. Commit `feat(gui): operation progress view model`.

### Task 3: Compressão

**Files:**
- Create: `src/Turbozip.Gui/{Engine.cs,Services/IDialogs.cs,ViewModels/CompressViewModel.cs}`, `tests/Turbozip.Gui.Tests/{FakeDialogs.cs,TempDir.cs,CompressViewModelTests.cs}`

**Interfaces:**
- Consumes: `CompressRequest`, `CompressionSettings(Level, Threads, BlockSize, VolumeSize)`, `OperationViewModel`.
- Produces:

```csharp
public sealed record Engine(CompressArchive Compress, ExtractArchive Extract, ListArchive List, IArchiveReaderFactory Readers)
{
    public static Engine Create();   // a mesma composição do Program.cs da CLI
}

public interface IDialogs
{
    Task<IReadOnlyList<string>> PickFilesAsync();
    Task<IReadOnlyList<string>> PickFoldersAsync();
    Task<string?> PickArchiveAsync();
    Task<string?> PickOutputAsync(string suggested);
    Task<string?> PickDestinationAsync();
    Task<string?> AskPasswordAsync(string archiveName, bool wrong);
    Task<bool> ConfirmAsync(string question);
}

public sealed record InputItem(string Path, string SizeText);   // tamanho do arquivo ou "folder"

public sealed partial class CompressViewModel : ObservableObject
{
    public CompressViewModel(Engine engine, IDialogs dialogs, Action<OperationViewModel> show);
    public static IReadOnlyList<long?> VolumeSizes { get; }   // null, 100<<20, 700<<20, 4L<<30
    public ObservableCollection<InputItem> Inputs { get; }
    public void AddPaths(IEnumerable<string> paths);          // ignora repetidos
    // Output, Level = 6, Password = "", Repeat = "", VolumeIndex = 0, ErrorMessage
    // Commands: AddFiles, AddFolders, BrowseOutput, Remove(InputItem), Clear, Compress
}
```

`Output` é sugerido ao entrar o primeiro item e não muda depois: `<pasta do item>/<nome sem extensão>.zip`; para raiz de unidade, `archive.zip`. `Compress` fica desabilitado sem entradas ou com `Output` em branco. Senha vazia = sem senha. Antes de gravar, se existir `Output` (ou `Output + ".001"` com volumes), `ConfirmAsync($"Replace {nome}?")`; "sim" usa `OverwritePolicy.Overwrite`, "não" não faz nada. A operação é `new OperationViewModel($"Compressing {nome}", $"Compressed {nome}", ...)`. Depois de sucesso, `Password` e `Repeat` voltam a vazio.

- [ ] **Step 1:** Testes (o `show` do teste guarda a operação e o teste chama `RunAsync`):
  - `Compress_CreatesArchiveWithDefaults`: arquivo de 100 KiB → `State == Succeeded`, o ZIP existe, `Engine.List.Execute` tem a entrada.
  - `FirstInput_SuggestsOutput`; `AddPaths_IgnoresDuplicates`.
  - `Compress_Disabled_WithoutInputsOrOutput`.
  - `PasswordMismatch_ShowsError_AndDoesNotStart`: `ErrorMessage == "The passwords do not match."`, `show` não chamado.
  - `Password_EncryptsEntries`: `Encryption == EntryEncryption.Aes`.
  - `ExistingOutput_Refused_KeepsFile`: conteúdo `"old"` intacto, `show` não chamado; `ExistingOutput_Confirmed_Replaces`.
  - `ExistingVolume_AsksToo`: só `out.zip.001` existe, `VolumeIndex = 1` → `ConfirmAsync` chamado.
- [ ] **Step 2:** Rodar. Expected: FAIL.
- [ ] **Step 3:** Implementar. `FakeDialogs` devolve valores configuráveis e grava as perguntas feitas.
- [ ] **Step 4:** Passam. Commit `feat(gui): compress view model`.

### Task 4: Arquivo aberto e extração

**Files:**
- Create: `src/Turbozip.Gui/ViewModels/ArchiveViewModel.cs`, `tests/Turbozip.Gui.Tests/ArchiveViewModelTests.cs`

**Interfaces:**
- Consumes: `ExtractRequest(Archive, Destination, Password, Overwrite, Threads, Only)`, `ArchiveEntry`, `IArchiveReaderFactory.Open(path, password)`, `IArchiveReader.OpenEntry`, `Engine`, `IDialogs`.
- Produces:

```csharp
public sealed record EntryRow(ArchiveEntry Entry)
{
    // Name, Size e Packed (vazios em pasta), Modified ("yyyy-MM-dd HH:mm"), IsEncrypted
}

public sealed partial class ArchiveViewModel : ObservableObject
{
    public static Task<ArchiveViewModel> OpenAsync(string path, Engine engine, IDialogs dialogs, Action<OperationViewModel> show);
    public string Name { get; }      // "data.zip"
    public string Summary { get; }   // "6 entries, 202.2 GiB, password protected"
    public IReadOnlyList<EntryRow> Entries { get; }
    public ObservableCollection<EntryRow> Selected { get; }
    // Destination, OverwriteIndex (0 Fail, 1 Overwrite, 2 Skip), SelectedLabel ("Extract 2 selected"), ErrorMessage
    // Commands: Browse, ExtractAll, ExtractSelected
}
```

`OpenAsync` roda `List.Execute` em `Task.Run` e deixa a `TurbozipException` subir. `Destination` padrão: pasta do arquivo + nome sem `.zip`/`.zip.001`. `ExtractSelected` fica desabilitado sem seleção e passa os nomes em `Only` (uma pasta inclui o que está dentro).

**Senha:** se algo a extrair é criptografado (incluindo filhos de pasta selecionada), perguntar antes de trocar de página e conferir abrindo a primeira entrada criptografada (`Readers.Open(path, pw).OpenEntry(e).Dispose()`, em `Task.Run`). `WrongPassword` pergunta de novo com `wrong: true`; `null` desiste. Outra `TurbozipException`, `IOException` ou `UnauthorizedAccessException` vai para `ErrorMessage`.

- [ ] **Step 1:** Testes, com arquivos gerados pelo próprio `Engine.Compress`:
  - `Open_ListsEntries_AndSummary`.
  - `ExtractAll_RestoresFiles`: conteúdo idêntico.
  - `ExtractSelected_Folder_ExtractsOnlyItsContent`.
  - `ExistingFile_FailsByDefault` (`State == Failed`, arquivo antigo intacto) e `ExistingFile_Skip_Keeps`.
  - `Encrypted_AsksAgainAfterWrongPassword`: `FakeDialogs` responde `"bad"` e depois a certa → duas perguntas, a segunda com `wrong: true`, extração com sucesso.
  - `Encrypted_CancelledPrompt_ExtractsNothing`: `show` não chamado, pasta de destino não existe.
  - `UnencryptedSelection_DoesNotAsk`.
- [ ] **Step 2:** Rodar. Expected: FAIL.
- [ ] **Step 3:** Implementar.
- [ ] **Step 4:** Passam. Commit `feat(gui): archive view model`.

### Task 5: Navegação, arrastar e fechar

**Files:**
- Create: `src/Turbozip.Gui/ViewModels/MainViewModel.cs`, `tests/Turbozip.Gui.Tests/MainViewModelTests.cs`

**Interfaces:**
- Consumes: os três ViewModels anteriores.
- Produces:

```csharp
public sealed class StartPage;

public sealed partial class MainViewModel : ObservableObject
{
    public MainViewModel(Engine engine, IDialogs dialogs);
    public object Page { get; }          // StartPage | CompressViewModel | ArchiveViewModel | OperationViewModel
    public string Title { get; }         // "TurboZip" ou "data.zip - TurboZip"
    public bool IsBusy { get; }          // operação em andamento
    public Task OpenPathsAsync(IReadOnlyList<string> paths);
    public Task CancelAndWaitAsync();
    public static string? ArchiveOf(string path);  // .zip → ele; .zip.001/.002… → o .001; outro → null
    // ErrorMessage; Commands: AddFiles, AddFolder, OpenArchive, Back
}
```

Regras de `OpenPathsAsync`:

| Página atual | Um só arquivo com `ArchiveOf != null` | Outra coisa |
|---|---|---|
| início ou arquivo aberto | abre o arquivo | compressão nova com os itens |
| compressão | adiciona como entrada | adiciona como entrada |
| operação em andamento | ignora | ignora |
| operação terminada | volta ao início e aplica a primeira linha | idem |

Ao `Closed` de uma operação: sucesso → `StartPage`; falha ou cancelamento → a página de onde veio, com os campos preservados. Erro ao abrir um arquivo fica em `ErrorMessage` na página atual. `ArchiveOf` ignora maiúsculas.

- [ ] **Step 1:** Testes:
  - `ArchiveOf_Cases`: `a.zip`, `A.ZIP`, `a.zip.001`, `a.zip.002` → `.001`; `a.txt`, `a.001`, pasta → `null`.
  - `Drop_LaterVolume_OpensTheSet`: comprimir com volume de 64 KiB, soltar o `.002` → `Page` é `ArchiveViewModel` com a entrada.
  - `Drop_OnCompressPage_AddsZipAsInput`; `Drop_TwoFiles_StartsCompression`.
  - `Drop_CorruptZip_StaysAndShowsError`.
  - `Close_AfterFailure_ReturnsToCompress_WithInputs`; `Close_AfterSuccess_ReturnsToStart`.
  - `CancelAndWait_LeavesNoTemporaries`: compressão de 64 MiB aleatórios, nível 9; cancelar logo após iniciar; `State` é `Cancelled` ou `Succeeded`, e em nenhum caso há `*.tmp` na pasta.
- [ ] **Step 2:** Rodar. Expected: FAIL.
- [ ] **Step 3:** Implementar.
- [ ] **Step 4:** Passam. Commit `feat(gui): navigation and drop rules`.

### Task 6: Telas

**Files:**
- Create: `src/Turbozip.Gui/Views/{StartView,CompressView,ArchiveView,OperationView,PromptWindow}.axaml(.cs)`, `Controls/BlockGrid.cs`, `Services/WindowDialogs.cs`, `tests/Turbozip.Gui.Tests/{ViewTests.cs,BlockGridTests.cs}`
- Modify: `App.axaml(.cs)`, `Views/MainWindow.axaml(.cs)`

**Interfaces:**
- Consumes: tudo acima.
- Produces: `sealed class BlockGrid : Control { double Fraction; static int FilledCells(double fraction, int cells); }`; `sealed class WindowDialogs(Window owner) : IDialogs`.

Cores em `ThemeDictionaries` (o tema segue o sistema), e a mesma cor de destaque no `FluentTheme.Palettes`:

| Chave | Claro | Escuro |
|---|---|---|
| Ground | `#F3F5F8` | `#141A21` |
| Surface | `#FFFFFF` | `#1C242E` |
| Ink | `#15202B` | `#E8EDF3` |
| Muted | `#536070` | `#9AA6B6` |
| Line | `#D5DBE3` | `#2E3947` |
| Accent | `#1F4FD8` | `#6E93FF` |
| Selected | `#E5ECFC` | `#22335C` |
| EmptyBlock | `#DCE1E9` | `#2E3947` |
| Warning | `#7A4B00` | `#E0A84E` |
| Error | `#B3261E` | `#FF8A80` |

- `BlockGrid`: células de 14 px com 3 px de vão, 12 linhas, quantas colunas couberem; preenche em ordem de leitura com `floor(fraction * cells)`. É a barra de progresso (`AutomationProperties.Name` = percentual).
- `MainWindow`: `ContentControl` ligado a `Page` com um `DataTemplate` por tipo; `DragDrop.AllowDrop`; no `Drop`, `e.DataTransfer.TryGetFiles()` → `TryGetLocalPath()`, ignorando nulos (confirmar o nome do método no 12.2.2, o guia de migração só cita `DataTransfer`). No `Closing` com `IsBusy`: `e.Cancel = true`, `await CancelAndWaitAsync()`, `Close()`.
- `OperationView`: `DispatcherTimer` de 100 ms chamando `Refresh` enquanto `Running`; botão Cancel vira Close ao terminar; avisos em lista rolável.
- `ArchiveView`: `ListBox` com `SelectionMode="Multiple"`, `SelectedItems` ligado a `Selected`, painel virtualizado; quatro colunas em `Grid`, cabeçalho separado. Sem pacote de DataGrid.
- `WindowDialogs`: `StorageProvider` (`OpenFilePickerAsync`, `OpenFolderPickerAsync`, `SaveFilePickerAsync` sem o aviso próprio de sobrescrita, se a opção existir, porque o ViewModel pergunta). `PromptWindow` é um modal único para senha (campo mascarado) e confirmação.
- Todo campo tem `Label` com `Target`; botão só com ícone tem `AutomationProperties.Name`. Enter aciona a ação principal, Esc cancela o modal.

- [ ] **Step 1:** Testes:
  - `FilledCells`: (0, 564) → 0; (0.42, 564) → 236; (0.999, 564) → 563; (1, 564) → 564; fora de 0..1 é limitado.
  - `EachPage_GetsItsView` (`[AvaloniaTheory]`): definir a página pelo ViewModel e achar a view correspondente em `GetVisualDescendants()`.
  - `ArchiveList_IsVirtualized`: ZIP com 70.000 arquivos vazios gerado com `System.IO.Compression.ZipArchive`; após `Show` e layout, menos de 100 `ListBoxItem` realizados.
  - `Selecting_Rows_EnablesExtractSelected`.
- [ ] **Step 2:** Rodar. Expected: FAIL.
- [ ] **Step 3:** Implementar conforme o artefato.
- [ ] **Step 4:** Passam. `dotnet run --project src/Turbozip.Gui` e percorrer: soltar pasta, comprimir com senha, abrir o resultado, errar a senha, extrair a seleção, cancelar uma compressão, nos temas claro e escuro. Comparar com o artefato e relatar as diferenças.
- [ ] **Step 5:** Commit `feat(gui): views, block progress and dialogs`.

### Task 7: README e CI verde

**Files:**
- Modify: `README.md`

- [ ] **Step 1:** Seção "Interface gráfica": como rodar (`dotnet run --project src/Turbozip.Gui`), o que faz, e a regra de arrastar um `.zip`.
- [ ] **Step 2:** `dotnet build -c Release` e `dotnet test -c Release` sem falhas. Commit `docs: GUI section in the README`.
- [ ] **Step 3:** Com o ok do usuário: push, PR e Auto-fix ligado. Expected: CI verde nos dois sistemas, incluindo o publish AOT da GUI e o teste de fumaça. Aviso de trim ou AOT vindo do Avalonia é falha a corrigir, não a suprimir em bloco.
