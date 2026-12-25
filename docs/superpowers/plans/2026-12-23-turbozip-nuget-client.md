# Turbozip.Client (pacote NuGet) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Pacote `Turbozip.Client` (netstandard2.0) que controla o executável `turbozip` com API assíncrona tipada e leva os binários `win-x64` e `linux-x64`.

**Architecture:** O cliente não referencia o motor: inicia o executável com `--json`, lê um evento NDJSON por linha da saída padrão e manda a senha e o `cancel` pela entrada padrão. Quatro peças: montagem de argumentos, leitura do protocolo, execução do processo e localização do executável. O pacote leva os binários em `tools/{rid}/` e um `.targets` os copia para a saída de qualquer projeto.

**Tech Stack:** C#, netstandard2.0, `System.Diagnostics.Process`, `System.Text.Json` (`JsonDocument`, sem reflexão), MSBuild `.targets`, xUnit (testes em net10.0), GitHub Actions.

**Spec:** `docs/superpowers/specs/2026-12-23-turbozip-design.md` (seções 8, 9, 10, 12, 13). Contrato real da CLI: `src/Turbozip.Cli/{Program,Reporter,PasswordInput}.cs` e a seção "Protocolo `--json`" do `README.md`.

## Global Constraints

- `Turbozip.Client`: `netstandard2.0`, `LangVersion` latest, `Nullable` ligado, `TreatWarningsAsErrors`; `ImplicitUsings` e `IsAotCompatible` desligados no csproj (o `Directory.Build.props` os liga e o netstandard2.0 não os aceita).
- Nenhuma referência a projeto do motor. Única dependência de produção: `System.Text.Json` 10.0.x, versão fixada.
- Todo `await` da biblioteca usa `ConfigureAwait(false)`.
- Protocolo `"v":1`. Eventos: `start{totalBytes}`, `progress{bytes,totalBytes,entry,bytesPerSecond}`, `entry{name,size,compressedSize,modified,encrypted}`, `warning{message}`, `error{code,message}`, `done{elapsedMs}`.
- `code`: `failure`, `usage`, `wrongPassword`, `corruptArchive`, `unsupportedFeature`, `unsafePath`, `destinationExists`, `cancelled`. Códigos de saída: 0, 1 falha, 2 uso, 3 senha, 4 corrompido, 5 cancelado.
- Senha nunca vira argumento: só a primeira linha da entrada padrão, em UTF-8 sem BOM.
- Opção não informada não vira argumento: os padrões (nível **6**, bloco 1 MiB, threads = núcleos) são os da CLI.
- Binários: `win-x64` e `linux-x64`. arm64 fica para depois.
- Código e identificadores em inglês. TDD. Um commit por task, no mínimo.
- Trabalhar no branch `feat/nuget-client`, criado de `main`. Push, merge e publicação no NuGet só com o ok do usuário.
- Antes de rodar a suíte inteira (ela grava arquivos de até 1 GiB) ou qualquer benchmark, avisar o usuário e esperar. Durante as tasks, rodar só `tests/Turbozip.Client.Tests`.
- A máquina local não tem o linker C++: AOT só no CI.

## Review Focus

1. `Include = []` (seleção vazia calculada pelo programa): a CLI trataria como "tudo". Esperado: `ArgumentException`, nada extraído. (Task 1)
2. `Password = ""` ou com quebra de linha: viraria arquivo sem senha ou senha truncada. Esperado: `ArgumentException`. (Task 1)
3. Linux: o bit de execução se perde ao restaurar o pacote. Esperado: o cliente faz `chmod` e roda. (Tasks 3 e 5)
4. Milhares de entradas ou `Include` no Windows estourando a linha de comando: `ArgumentException` que explica o limite, não `Win32Exception`. (Task 1)
5. Caminhos com espaço, aspas, `\` final ou começando com `-`: chegam intactos à CLI. (Tasks 1 e 3)

## Limitações conhecidas (vão para o README)

- Se o processo que usa o pacote morrer, o `turbozip` já iniciado continua até terminar (a CLI não trata o fim da entrada como cancelamento).
- No Windows a linha de comando tem cerca de 32 mil caracteres: para muitos arquivos, passar a pasta.
- Numa morte forçada no meio da troca de volumes com `Overwrite`, os volumes antigos podem ficar como `*.tmp`; o cliente não os apaga.

## File Structure

```
src/Turbozip.Client/
  Turbozip.Client.csproj  README.md
  TurbozipClient.cs           operações públicas
  Options.cs                  opções, enum ExistingFiles
  Models.cs                   TurbozipProgress, TurbozipResult, TurbozipEntry
  Exceptions.cs               TurbozipException e derivadas
  CommandLine.cs              opções -> argumentos, validação, aspas
  Protocol.cs                 linha NDJSON -> evento, código -> exceção
  CliProcess.cs               processo, senha, leitura, cancelamento
  ExecutableLocator.cs        onde está o turbozip, chmod
  Temporaries.cs              limpeza após morte forçada
  build/Turbozip.Client.targets
  buildTransitive/Turbozip.Client.targets
tests/Turbozip.Client.Tests/      CommandLineTests, ProtocolTests, ClientTests, CancellationTests
tests/Turbozip.Client.Smoke/      consumidor do .nupkg (fora do slnx)
```

---

### Task 1: Projeto, tipos públicos e montagem de argumentos

**Files:**
- Create: `src/Turbozip.Client/{Turbozip.Client.csproj,Options.cs,CommandLine.cs}`, `tests/Turbozip.Client.Tests/{Turbozip.Client.Tests.csproj,CommandLineTests.cs}`
- Modify: `Turbozip.slnx`

**Interfaces:**
- Produces (namespace `Turbozip.Client`):

```csharp
public enum ExistingFiles { Fail, Overwrite, Skip }
public sealed class TurbozipClientOptions { string? ExecutablePath; TimeSpan CancelTimeout = 10 s; }
public sealed class CompressOptions { int? Level; int? Threads; long? BlockSize; long? VolumeSize; string? Password; ExistingFiles ExistingFiles; }
public sealed class ExtractOptions { string? Password; ExistingFiles ExistingFiles; int? Threads; IReadOnlyCollection<string>? Include; }
// todos com { get; set; }

internal static class CommandLine
{
    static string[] Compress(IEnumerable<string> inputs, string output, CompressOptions options);
    static string[] Extract(string archive, string destination, ExtractOptions options);
    static string[] Test(string archive, string? password);
    static string[] List(string archive);
    static string Join(IReadOnlyList<string> args, bool windows);  // windows aplica o limite
}
```

O csproj de testes segue os demais (xUnit 2.9.3), referencia `Turbozip.Client` e `Turbozip.Cli`, e o cliente declara `InternalsVisibleTo`. Não há `IsExternalInit` no netstandard2.0: nada de `record` ou `init` no cliente.

Regras:
- Caminhos (entradas, saída, arquivo, destino) passam por `Path.GetFullPath`, o que impede que comecem com `-`.
- Nome de `Include` que começa com `-` ganha o prefixo `./` (a CLI o remove).
- `compress`, `extract` e `test` sempre levam `--json --password-stdin`; `list` leva só `--json`. `--encrypt` se `Password != null`.
- Tamanhos vão em bytes, números em `CultureInfo.InvariantCulture`. `ExistingFiles.Overwrite` → `--overwrite`, `Skip` → `--skip-existing`.
- Validação de faixa (nível, threads, bloco, volume) fica na CLI.
- `Join` segue as regras de `CommandLineToArgvW` (o .NET no Linux usa as mesmas). Com `windows`, resultado acima de 32.000 caracteres lança `ArgumentException` citando o limite e sugerindo passar a pasta.

- [ ] **Step 1: Testes** (`F(x)` = `Path.GetFullPath(x)`):

```csharp
Assert.Equal(["compress", F("a"), "-o", F("x.zip"), "--json", "--password-stdin"],
    CommandLine.Compress(["a"], "x.zip", new()));
Assert.Equal(
    ["compress", F("a"), "-o", F("x.zip"), "--level", "1", "--threads", "2", "--block-size", "65536",
     "--volume-size", "1048576", "--encrypt", "--overwrite", "--json", "--password-stdin"],
    CommandLine.Compress(["a"], "x.zip", new() { Level = 1, Threads = 2, BlockSize = 65536,
        VolumeSize = 1 << 20, Password = "p", ExistingFiles = ExistingFiles.Overwrite }));
// nenhum argumento contém a senha
Assert.Contains("./-x", CommandLine.Extract("x.zip", "d", new() { Include = ["-x", "a/b"] }));
Assert.Throws<ArgumentException>(() => CommandLine.Extract("x.zip", "d", new() { Include = [] }));
Assert.Throws<ArgumentException>(() => CommandLine.Compress([], "x.zip", new()));
// Password "", "a\nb" e "a\r" lançam ArgumentException em Compress, Extract e Test
Assert.Equal("a \"b c\" \"d\\\"e\" \"f g\\\\\" \"\"", CommandLine.Join(["a", "b c", "d\"e", @"f g\", ""], windows: true));
Assert.Throws<ArgumentException>(() => CommandLine.Join([new string('a', 40_000)], windows: true));
CommandLine.Join([new string('a', 40_000)], windows: false); // não lança
```

- [ ] **Step 2:** `dotnet test tests/Turbozip.Client.Tests`. Expected: FAIL (tipos não existem).
- [ ] **Step 3:** Implementar.
- [ ] **Step 4:** Mesmo comando. Expected: PASS, sem avisos de build.
- [ ] **Step 5:** Commit `feat(client): project, options and command line`.

### Task 2: Protocolo, modelos e exceções

**Files:**
- Create: `src/Turbozip.Client/{Models.cs,Exceptions.cs,Protocol.cs}`, `tests/Turbozip.Client.Tests/ProtocolTests.cs`
- Modify: `src/Turbozip.Client/Turbozip.Client.csproj` (pacote `System.Text.Json`)

**Interfaces:**
- Produces:

```csharp
public sealed class TurbozipProgress { long ProcessedBytes; long TotalBytes; string CurrentEntry; long BytesPerSecond; }
public sealed class TurbozipResult { IReadOnlyList<string> Warnings; TimeSpan Elapsed; }
public sealed class TurbozipEntry { string Name; long Size; long CompressedSize; DateTimeOffset Modified; bool IsEncrypted; bool IsDirectory /* Name termina em "/" */; }

public enum TurbozipErrorCode { Failure, Usage, WrongPassword, CorruptArchive, UnsupportedFeature, UnsafePath, DestinationExists }
public class TurbozipException : Exception { TurbozipErrorCode Code; int? ExitCode; }
// derivadas sealed: TurbozipUsageException, WrongPasswordException, CorruptArchiveException,
// UnsupportedFeatureException, UnsafePathException, DestinationExistsException

internal sealed class CliEvent { string Type; /* demais campos anuláveis, mesmos nomes do protocolo */ }
internal static class Protocol
{
    static CliEvent Parse(string line);                                   // TurbozipException se não for JSON ou v != 1
    static Exception ToException(string code, string message, int exitCode, CancellationToken ct);
}
```

`cancelled` vira `OperationCanceledException(message, ct)`. `failure` e códigos desconhecidos viram a base `TurbozipException` com `Failure` (o código desconhecido entra na mensagem). Campos e tipos de evento desconhecidos são ignorados.

- [ ] **Step 1: Testes:**
  - `Parse_ReadsEveryEventType`: uma linha literal de cada um dos 7 tipos, no formato do `Reporter` (inclui `"name":"a\u00E7\u00E3o.txt"` → `ação.txt` e `"modified":"2026-01-02T03:04:06+00:00"`).
  - `Parse_IgnoresUnknownFieldsAndTypes`.
  - `Parse_Rejects` para `"v":2`, linha que não é JSON e objeto sem `type`: `TurbozipException` com a linha na mensagem.
  - `Theory ToException`: cada `code` → tipo e `Code` esperados; `cancelled` → `OperationCanceledException`; `"novoCodigo"` → base, `Failure`.
- [ ] **Step 2:** FAIL. **Step 3:** Implementar com `JsonDocument`. **Step 4:** PASS. Commit `feat(client): protocol and exceptions`.

### Task 3: Executar o processo

**Files:**
- Create: `src/Turbozip.Client/{TurbozipClient.cs,CliProcess.cs,ExecutableLocator.cs}`, `tests/Turbozip.Client.Tests/ClientTests.cs`

**Interfaces:**
- Consumes: Tasks 1 e 2.
- Produces:

```csharp
public sealed class TurbozipClient(TurbozipClientOptions? options = null)
{
    Task<TurbozipResult> CompressAsync(IEnumerable<string> inputs, string output, CompressOptions? options = null,
        IProgress<TurbozipProgress>? progress = null, CancellationToken cancellationToken = default);
    Task<TurbozipResult> ExtractAsync(string archive, string destination, ExtractOptions? options = null,
        IProgress<TurbozipProgress>? progress = null, CancellationToken cancellationToken = default);
    Task<TurbozipResult> TestAsync(string archive, string? password = null,
        IProgress<TurbozipProgress>? progress = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TurbozipEntry>> ListAsync(string archive, CancellationToken cancellationToken = default);
}

internal static class ExecutableLocator
{
    static string Find(string? explicitPath, IEnumerable<string> roots);   // FileNotFoundException listando os caminhos tentados
    static IEnumerable<string> DefaultRoots();  // BaseDirectory, BaseDirectory/bin, pasta do Turbozip.Client.dll
}
```

`Find`: `explicitPath` vence; senão `{root}/turbozip/{rid}/turbozip[.exe]`. Windows de 64 bits → `win-x64`; Linux x64 → `linux-x64`; o resto → `PlatformNotSupportedException` (só quando não há `explicitPath`). `BaseDirectory/bin` atende ASP.NET no .NET Framework. No Linux, `chmod` 0755 por `DllImport("libc")` antes de iniciar, ignorando a falha (pasta somente leitura).

`CliProcess`:
- `UseShellExecute = false`, `CreateNoWindow = true`, três fluxos redirecionados, `StandardOutputEncoding` UTF-8.
- A senha (linha vazia se não houver) é escrita como bytes UTF-8 em `StandardInput.BaseStream`, terminada em `\n`; o fluxo fica aberto.
- Lê stdout linha a linha e stderr inteiro em paralelo; espera a saída pelo evento `Exited` (não há `WaitForExitAsync`).
- `start` reporta progresso com 0 bytes; `done` reporta um último com `ProcessedBytes = TotalBytes` (a CLI não garante o 100%).
- Sucesso = evento `done` e saída 0. Evento `error` → `Protocol.ToException`. Sem nenhum dos dois: `TurbozipException` com o código de saída e os últimos 2.000 caracteres do stderr.

- [ ] **Step 1: Testes** contra a CLI real: `ExecutablePath` = `TURBOZIP_EXE`, senão o apphost `turbozip[.exe]` em `AppContext.BaseDirectory` (confirmar que o build o copia; se não, ajustar o csproj de testes).
  - `RoundTrip`: árvore com um arquivo de 500.000 bytes aleatórios e `ação.txt`; compress, list, test, extract; bytes iguais; progresso começa em 0 e termina em `TotalBytes`.
  - `Password_RoundTrips`; `WrongPassword_Throws_WrongPasswordException` (`ExitCode == 3`); `ExistingOutput_Throws_DestinationExistsException`; `Truncated_Throws_CorruptArchiveException`.
  - `Skip_ReturnsWarnings`.
  - `OddNames_ReachTheCli`: pasta `com espaço`, saída `-x y.zip` relativa, `Include = ["-n.txt"]`.
  - `MissingExecutable_Throws_FileNotFound` citando o caminho.
  - `ProcessWithoutProtocol_Throws_TurbozipException`: `ExecutablePath` apontando para o `dotnet` (sai com erro sem JSON).
  - `DoesNotPostToCallerContext`: com um `SynchronizationContext` cujo `Post` lança, `ListAsync(...).GetAwaiter().GetResult()` termina.
  - `Find_PrefersExplicit`, `Find_UsesFirstRootThatHasIt`, mensagem lista todos os tentados.
  - Só no Linux: `Find` seguido de execução funciona com o arquivo sem bit de execução (copiar o apphost e seus `.dll`/`.json` para uma pasta temporária e remover o bit).
- [ ] **Step 2:** FAIL. **Step 3:** Implementar. **Step 4:** PASS. Commit `feat(client): run the command line`.

### Task 4: Cancelamento e limpeza

**Files:**
- Create: `src/Turbozip.Client/Temporaries.cs`, `tests/Turbozip.Client.Tests/CancellationTests.cs`
- Modify: `src/Turbozip.Client/{CliProcess.cs,TurbozipClient.cs}`, `tests/Turbozip.IntegrationTests/CliTests.cs`

**Interfaces:**
- Produces: `internal static void Temporaries.Delete(string folder, string namePrefix, bool recursive, DateTime startedUtc)`

Comportamento:
- Token já cancelado: `OperationCanceledException` sem iniciar processo.
- Ao cancelar: escreve `cancel\n` (ignora `IOException`), espera `CancelTimeout`, então `Kill`. `list` não tem canal de entrada: `Kill` direto.
- Se `done` chegou e a saída foi 0, a operação é sucesso mesmo com o token cancelado: o resultado está no disco.
- Depois de um `Kill`, e só depois de o processo sair, `Temporaries.Delete`: compress → pasta da saída, prefixo = nome da saída; extract → destino, recursivo, prefixo vazio; test e list não criam nada. Ao fim, `OperationCanceledException`.
- `Delete` apaga só o que: casa com `\.[0-9a-f]{32}\.tmp$`, começa com o prefixo, tem `LastWriteTimeUtc >= startedUtc - 2 s` (poupa os volumes antigos renomeados) e abre com `FileShare.None` (poupa o que outra operação está gravando). Erros de E/S e de permissão são engolidos: a limpeza nunca esconde o cancelamento.

- [ ] **Step 1: Testes** (o progresso é um `IProgress` síncrono que cancela no primeiro relato; entrada = arquivo de 256 MiB via `SetLength`, `Level = 9`, `Threads = 1`):
  - `Cancel_Compress_Throws_AndLeavesNoFiles`, com e sem `VolumeSize = 65536`.
  - `Cancel_Extract_Throws_AndLeavesNoFiles`.
  - `ZeroCancelTimeout_KillsAndCleans`.
  - `AlreadyCancelled_StartsNothing` (com `ExecutablePath` inexistente: não lança `FileNotFoundException`).
  - `Delete_RemovesOnlyItsOwn`: quatro arquivos (temporário recente; recente mas aberto com `FileShare.None`; antigo; `notes.tmp`) → só o primeiro some.
  - Em `CliTests`, `PasswordStdin_AcceptsUtf8Bom`: entrada `"\uFEFF" + Password + "\n"` abre um arquivo com senha (o .NET Framework pode escrever o BOM sozinho).
- [ ] **Step 2:** FAIL (o do BOM deve passar de cara: fixa uma garantia existente). **Step 3:** Implementar. **Step 4:** `dotnet test tests/Turbozip.Client.Tests` e `dotnet test tests/Turbozip.IntegrationTests --filter FullyQualifiedName~Bom`. Expected: PASS.
- [ ] **Step 5:** Commit `feat(client): cancellation and cleanup`.

### Task 5: Pacote, consumidor de prova e CI

**Files:**
- Create: `src/Turbozip.Client/{README.md,build/Turbozip.Client.targets,buildTransitive/Turbozip.Client.targets}`, `tests/Turbozip.Client.Smoke/{Turbozip.Client.Smoke.csproj,Program.cs,nuget.config}`
- Modify: `src/Turbozip.Client/Turbozip.Client.csproj`, `.github/workflows/ci.yml`, `README.md`

**Interfaces:**
- Consumes: a API das Tasks 1 a 4.
- Produces: `dotnet pack src/Turbozip.Client -p:TurbozipBinaries=<pasta>`, onde a pasta tem `win-x64/turbozip.exe` e `linux-x64/turbozip`.

Pacote: `PackageId` `Turbozip.Client`, `Version` `0.1.0`, `PackageLicenseExpression` `MIT`, `PackageReadmeFile`, XML docs ligados. Binários em `tools/{rid}/`. `pack` sem a propriedade ou com um binário faltando **falha** com mensagem (nunca gerar pacote sem executável). `build/` só importa o de `buildTransitive/`, que é:

```xml
<Project>
  <ItemGroup>
    <None Include="$(MSBuildThisFileDirectory)../tools/win-x64/turbozip.exe" Link="turbozip/win-x64/turbozip.exe"
          CopyToOutputDirectory="PreserveNewest" Visible="false" />
    <None Include="$(MSBuildThisFileDirectory)../tools/linux-x64/turbozip" Link="turbozip/linux-x64/turbozip"
          CopyToOutputDirectory="PreserveNewest" Visible="false" />
  </ItemGroup>
</Project>
```

Smoke: `TargetFrameworks` `net48;net10.0`, `PackageReference` 0.1.0 vinda da pasta do `nuget.config` (`artifacts/nuget`), sem herdar o `Directory.Build.props` das propriedades que quebram (arquivo próprio se preciso). O programa define `Console.InputEncoding = Encoding.UTF8`, usa `new TurbozipClient()` sem `ExecutablePath`, faz ida e volta **com senha** em uma pasta temporária com espaço no nome e sai com 0 só se os bytes baterem.

- [ ] **Step 1:** Escrever o smoke. Gerar binários de teste sem AOT e empacotar:

```powershell
foreach ($rid in 'win-x64','linux-x64') { dotnet publish src/Turbozip.Cli -c Release -r $rid -p:PublishAot=false --self-contained -p:PublishSingleFile=true -o artifacts/bin/$rid }
```
```powershell
dotnet pack src/Turbozip.Client -c Release -p:TurbozipBinaries="$PWD/artifacts/bin" -o artifacts/nuget
```
```powershell
dotnet run --project tests/Turbozip.Client.Smoke -c Release -f net48 -p:RestorePackagesPath="$PWD/artifacts/pkgs"
```

Antes dos targets existirem, Expected: FAIL (`FileNotFoundException`). Apagar `artifacts/pkgs` entre tentativas, para não usar o pacote em cache.
- [ ] **Step 2:** Criar os `.targets` e os itens de pacote. Expected: o smoke sai com 0 em `-f net48` e `-f net10.0`; `dotnet publish` do smoke net10.0 leva a pasta `turbozip/`.
- [ ] **Step 3:** Conferir que `dotnet pack` sem `TurbozipBinaries` falha.
- [ ] **Step 4:** CI: o job `build` passa a subir `publish/` como artefato `cli-{rid}`; novo job `package` (Windows, `needs: build`) baixa os dois para `artifacts/bin/{rid}`, empacota, roda o smoke `net48` e `net10.0` e sobe o `.nupkg`; novo job `package-linux` (`needs: package`) baixa o `.nupkg` e roda o smoke `net10.0`. Nada é publicado no NuGet.org (etapa de release).
- [ ] **Step 5:** `README.md` do pacote: instalação, um exemplo de compress com progresso e cancelamento, exceções, limitações conhecidas e os avisos de senha do README principal. No README principal, um link para ele.
- [ ] **Step 6:** Commit `feat(client): NuGet package with the executables`. Com o ok do usuário, push e conferir o CI verde.
