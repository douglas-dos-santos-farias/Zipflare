# Turbozip: Motor e CLI Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** CLI Native AOT que comprime, extrai, lista e testa ZIP em paralelo, com senha, volumes e CI no GitHub Actions.

**Architecture:** Clean Architecture (Domain ← Application ← Infrastructure ← Cli). Um único pipeline produtor e consumidor com resultados em ordem serve compressão e extração. O ZIP é escrito e lido por código próprio; o `ZipArchive` do .NET só é usado para Deflate64.

**Tech Stack:** .NET 10, C#, `DeflateStream` + `ZLibCompressionOptions`, `System.IO.Hashing`, `System.Security.Cryptography`, `System.Threading.Channels`, `System.CommandLine`, xUnit, 7-Zip nos testes de integração.

**Spec:** `docs/superpowers/specs/2026-12-23-turbozip-design.md`

Este é o primeiro de quatro planos. NuGet, GUI e release/benchmark terão planos próprios depois deste, sobre as interfaces reais.

## Global Constraints

- `net10.0`, `Nullable` ligado, `TreatWarningsAsErrors`, `IsAotCompatible` nas bibliotecas, `PublishAot` na CLI.
- Código e identificadores em inglês. Sem biblioteca de mediator ou de mapeamento.
- Pacotes de produção permitidos: `System.IO.Hashing`, `System.CommandLine`.
- Padrões: nível 6, bloco 1 MiB (64 KiB a 16 MiB), threads = número de núcleos, volume mínimo 64 KiB.
- Gravação só com Deflate/Store e AES-256 (AE-2). ZipCrypto e Deflate64 são somente leitura.
- Senha nunca como argumento de linha de comando.
- Saída sempre em temporário, renomeada ao final; em volumes, `.001` por último.
- Destino existente: erro por padrão.
- Licença MIT.
- TDD: teste falhando antes do código. Um commit por task, no mínimo.

## Review Focus

1. Duas entradas com o mesmo nome (`a\data.db` e `b\data.db`, ou só diferindo em maiúsculas): erro antes de gravar; na extração, nunca sobrescrever em silêncio. (Tasks 6 e 7)
2. Regravar um arquivo em volumes com menos partes que antes: nenhum `.002+` antigo sobra. (Task 8)
3. Data de modificação anterior a 1980: comprime com 1980-01-01, sem exceção. (Task 4)
4. Nomes inválidos no Windows vindos de um ZIP do Linux (`CON`, `a:b`, `x.`): erro `UnsafePath`, sem criar fluxo alternativo. (Task 7)
5. Volume faltando no meio: erro que cita o nome da parte, sem arquivo de saída. (Task 8)

## File Structure

```
Turbozip.slnx  Directory.Build.props  .gitignore  .editorconfig  LICENSE  README.md
.github/workflows/ci.yml
src/Turbozip.Domain/          Errors, CompressionSettings, ArchiveEntry, BlockIndex, Crc32Combine, EntryPath
src/Turbozip.Application/     Ports, OrderedPipeline, PooledBuffer, UseCases/{Compress,Extract,List,Test}Archive
src/Turbozip.Infrastructure/  Deflate/, Zip/, Volumes/, Crypto/, FileSystem/
src/Turbozip.Cli/             Program, Commands, ProgressReporter, JsonProtocol, StdinControl
tests/Turbozip.{Domain,Application,Infrastructure}.Tests/
tests/Turbozip.IntegrationTests/   SevenZip helper + interop + CLI
```

---

### Task 1: Esqueleto, CI e premissas do formato

As duas premissas já passaram num teste descartável no Windows; aqui viram testes permanentes, que também valem no Linux.

**Files:** arquivos da raiz, `ci.yml`, os quatro projetos `src` e quatro de teste; Test: `tests/Turbozip.IntegrationTests/{AssumptionTests.cs,SevenZip.cs}`

**Interfaces:**
- Produces: `static class SevenZip { (int ExitCode, string Output) Run(params string[] args); }`, que procura `TURBOZIP_7Z`, depois `7z` no PATH, depois `C:\Program Files\7-Zip\7z.exe`. `sealed class TempDir : IDisposable { string Path; string File(string name, byte[] content); }`.

- [ ] **Step 1:** `git init`, `dotnet new sln`, projetos e referências na direção Cli → Infrastructure → Application → Domain. Propriedades em `Directory.Build.props`.
- [ ] **Step 2:** Escrever os testes:
  - `FlushedChunks_AreIndependentAndConcatenable`: três blocos de 100.000 bytes, cada um num `DeflateStream` novo, bytes copiados após `Flush()` (último após `Dispose`). Assert: cada bloco não final termina em `00 00 FF FF`; cada bloco descomprime sozinho; a concatenação descomprime para o original.
  - `SevenZip_AcceptsGapBeforeCentralDirectory`: ZIP com 2 entradas, 4096 bytes inseridos antes do diretório central, offset do EOCD ajustado. Assert: `7z t` sai com 0 e a saída não contém `Warning`.
- [ ] **Step 3:** `dotnet test`. Expected: PASS. **Se falhar, parar e rever o design.**
- [ ] **Step 4:** `ci.yml`: matriz `windows-latest` e `ubuntu-latest`, em push e pull request: `dotnet build -c Release`, `dotnet test -c Release`.
- [ ] **Step 5:** Commit `chore: scaffold solution, CI and format assumptions`. Criar o repositório no GitHub e fazer push só com confirmação do usuário; depois conferir o CI verde nos dois sistemas.

### Task 2: Domínio

**Files:** `src/Turbozip.Domain/*.cs`; Test: `tests/Turbozip.Domain.Tests/*.cs`

**Interfaces:**
- Produces:
  - `enum ErrorCode { Failure, Usage, WrongPassword, CorruptArchive, UnsupportedFeature, UnsafePath, DestinationExists, Cancelled }`
  - `sealed class TurbozipException(ErrorCode code, string message, Exception? inner = null)` com `ErrorCode Code`
  - `record CompressionSettings(int Level = 6, int? Threads = null, int BlockSize = 1 << 20, long? VolumeSize = null)` com `int DegreeOfParallelism`; valores fora dos limites lançam `Usage`
  - `enum EntryMethod { Store = 0, Deflate = 8, Deflate64 = 9 }`, `enum EntryEncryption { None, ZipCrypto, Aes256 }`, `enum OverwritePolicy { Fail, Overwrite, Skip }`
  - `record ArchiveEntry(string Name, long Size, long CompressedSize, uint Crc32, DateTimeOffset Modified, int? UnixMode, bool IsDirectory, EntryMethod Method, EntryEncryption Encryption)`
  - `record BlockIndex(int BlockSize, int[] CompressedSizes)` com `byte[] Serialize()` e `static BlockIndex? TryParse(ReadOnlySpan<byte> data, long deflateSize, long uncompressedSize)`
  - `static uint Crc32Combine.Combine(uint first, uint second, long secondLength)`
  - `static string EntryPath.Resolve(string destinationRoot, string entryName)`

Layout do índice (little-endian): `"TZIX"`, `u8` versão 1, `i32` tamanho do bloco, `i32` contagem, `u32[]` tamanhos, `u32` CRC32 de tudo anterior.

- [ ] **Step 1:** Testes:
  - `Combine_MatchesCrcOfWholeBuffer`: para cortes em 0, 1, 65536 e no fim de 200.000 bytes aleatórios, `Combine(crc(a), crc(b), b.Length) == crc(a+b)`.
  - `BlockIndex_RoundTrips`; `TryParse_ReturnsNull` para: magic errado, um byte alterado, truncado, soma dos tamanhos ≠ `deflateSize`, contagem ≠ `ceil(uncompressed / blockSize)`.
  - `Resolve_Throws_UnsafePath` para `../x`, `a/../../x`, `/etc/x`, `C:\x`, `\\srv\x`, nome vazio; `Resolve_Accepts` `a/b.txt` e `a\b.txt` dentro da raiz.
  - `Settings_Reject` nível 10, bloco 1024, threads 0, volume 1000.
- [ ] **Step 2:** `dotnet test tests/Turbozip.Domain.Tests`. Expected: FAIL.
- [ ] **Step 3:** Implementar. `Crc32Combine` usa a multiplicação de matrizes GF(2) do `crc32_combine` da zlib.
- [ ] **Step 4:** Testes passam. Commit `feat: domain model`.

### Task 3: Pipeline ordenado e codec deflate

**Files:** `Application/{PooledBuffer,OrderedPipeline,Ports/IBlockCodec}.cs`, `Infrastructure/Deflate/DeflateBlockCodec.cs`; Test: nos projetos de teste correspondentes

**Interfaces:**
- Produces:
  - `sealed class PooledBuffer : IDisposable` (`static Rent(int length)`, `Memory<byte> Memory`, `int Length`, `Trim(int length)`), sobre `ArrayPool<byte>.Shared`
  - `static Task OrderedPipeline.RunAsync<TIn,TOut>(IAsyncEnumerable<TIn> source, Func<TIn,TOut> work, Func<TOut,CancellationToken,ValueTask> sink, int degree, CancellationToken ct)`
  - `interface IBlockCodec { PooledBuffer Compress(ReadOnlyMemory<byte> input, bool isLast, int level); PooledBuffer Decompress(ReadOnlyMemory<byte> input, int uncompressedLength); }`

- [ ] **Step 1:** Testes:
  - `Sink_ReceivesResultsInSourceOrder` (200 itens, atraso aleatório, degree 8).
  - `InFlight_IsBounded`: sink bloqueado, degree 4; a fonte não produz mais que `2 * degree + 2` itens.
  - `WorkerException_PropagatesAndStopsSource`; `Cancellation_Throws_OperationCanceled` sem tarefa pendurada (timeout de 5 s).
  - `Codec_RoundTrips_Blocks` com 0, 1 e 1 MiB, aleatório e repetitivo, final e não final.
  - `Decompress_Throws_CorruptArchive` quando a saída é menor ou maior que `uncompressedLength`, ou o dado é lixo.
- [ ] **Step 2:** Rodar. Expected: FAIL.
- [ ] **Step 3:** Implementar. Pipeline: `Channel` limitado a `degree * 2` contendo `Task<TOut>`; o produtor enfileira `Task.Run`, o consumidor aguarda na ordem.
- [ ] **Step 4:** Passam. Commit `feat: ordered pipeline and deflate block codec`.

### Task 4: Escritor ZIP

**Files:** `Application/Ports/IArchiveWriter.cs`, `Infrastructure/Zip/{ZipArchiveWriter,ZipRecords,DosDateTime}.cs`; Test: `Infrastructure.Tests/ZipArchiveWriterTests.cs`

**Interfaces:**
- Produces:
  - `record EntrySource(string Name, long Size, DateTimeOffset Modified, int? UnixMode, bool IsDirectory)`
  - `interface IArchiveWriter : IAsyncDisposable { ValueTask BeginEntryAsync(EntrySource e, CancellationToken ct); ValueTask WriteBlockAsync(ReadOnlyMemory<byte> compressed, int uncompressedLength, uint crc32, CancellationToken ct); ValueTask EndEntryAsync(CancellationToken ct); ValueTask CompleteAsync(CancellationToken ct); }`
  - `interface IOutputFile : IAsyncDisposable { Stream Stream { get; } void Commit(DateTimeOffset? modified, int? unixMode); }` (descartar sem `Commit` apaga o temporário)
  - `ZipArchiveWriter(IOutputFile output, int blockSize)`; escreve só para a frente, e `CompleteAsync` chama `Commit`.

Formato: data descriptor (bit 3), UTF-8 (bit 11), Zip64 na entrada quando `Size >= 0xFF000000` e no fim quando offsets ou contagem exigirem. Índices das entradas com mais de um bloco vão após a última entrada. Extra field `0x5A54`: `u8` versão 1, `u64` offset, `u32` tamanho.

- [ ] **Step 1:** Testes, todos lendo com `System.IO.Compression.ZipArchive`: entrada vazia, de 1 bloco, de 3 blocos, pasta vazia, nome `ação.txt`; `Index_IsPresentOnlyForMultiBlockEntries`; `Writes70000Entries`; `Pre1980Timestamp_IsClampedTo1980`; `NeverSeeks` (stream que lança em `Seek`).
- [ ] **Step 2:** FAIL. **Step 3:** Implementar. **Step 4:** PASS. Commit `feat: zip writer with block index`.

Zip64 acima de 4 GiB é coberto na Task 11.

### Task 5: Sistema de arquivos e saída atômica

**Files:** `Application/Ports/IFileSystem.cs`, `Infrastructure/FileSystem/LocalFileSystem.cs`; Test: `Infrastructure.Tests/LocalFileSystemTests.cs`

**Interfaces:**
- Produces:
  - `record SourceFile(string FullPath, EntrySource Entry)`
  - `interface IFileSystem { IReadOnlyList<SourceFile> Scan(IReadOnlyList<string> inputs, string excludedPath, Action<string> warn); Stream OpenRead(string path); IOutputFile CreateOutput(string path, OverwritePolicy policy); void CreateDirectory(string path); }`
  - `IOutputFile` é o da Task 4. `CreateOutput` retorna `null` quando `Skip` e o destino existe.

- [ ] **Step 1:** Testes: nomes relativos com `/` para arquivo e pasta; pasta vazia incluída; `excludedPath` e seus volumes `.001+` fora do resultado; link simbólico ignorado com aviso (pular no Windows sem privilégio); `Pre1980` preserva o valor real aqui (o escritor é quem limita; completa o item 3 do Review Focus); `DisposeWithoutCommit_LeavesNothing`; `ExistingTarget_Fail_Throws_DestinationExists`; `Overwrite_ReplacesOnlyOnCommit`; leitura de arquivo aberto para escrita por outro handle funciona.
- [ ] **Step 2:** FAIL. **Step 3:** Implementar; temporário `<destino>.<guid>.tmp` na mesma pasta. **Step 4:** PASS. Commit `feat: local file system`.

### Task 6: Caso de uso de compressão

**Files:** `Application/UseCases/CompressArchive.cs`; Test: `Application.Tests/CompressArchiveTests.cs` (com `LocalFileSystem` e `ZipArchiveWriter` reais via referência no projeto de teste)

**Interfaces:**
- Consumes: Tasks 2 a 5.
- Produces:
  - `record ProgressInfo(long ProcessedBytes, long TotalBytes, string CurrentEntry)`
  - `record CompressRequest(IReadOnlyList<string> Inputs, string Output, CompressionSettings Settings, string? Password = null, OverwritePolicy Overwrite = OverwritePolicy.Fail)`
  - `interface IArchiveWriterFactory { IArchiveWriter? Create(string path, CompressionSettings settings, string? password, OverwritePolicy policy); }`
  - `CompressArchive(IFileSystem, IBlockCodec, IArchiveWriterFactory)` com `Task ExecuteAsync(CompressRequest, IProgress<ProgressInfo>?, Action<string>? warn, CancellationToken)`

Um só `OrderedPipeline` para todos os blocos de todos os arquivos, o que paraleliza arquivos pequenos entre si. O worker calcula deflate e CRC; o sink chama Begin/End. Cada arquivo é aberto e lido uma vez.

- [ ] **Step 1:** Testes: ida e volta (verificada com `ZipArchive`) para 0 bytes, 100 bytes, exatamente 2 blocos, 2 blocos + 1; árvore com 500 arquivos pequenos; `DuplicateNames_ThrowsBeforeCreatingOutput` (inclui diferença só de caixa); `FileShrinks_Or_Grows_Aborts` com `Failure`; `Cancel_LeavesNoFiles`; `UnreadableInput_LeavesNoFiles`; `EachInput_IsReadOnce` (contar bytes lidos = tamanho); progresso final = total.
- [ ] **Step 2:** FAIL. **Step 3:** Implementar. **Step 4:** PASS. Commit `feat: compress use case`.

### Task 7: Leitor ZIP, extrair, listar e testar

**Files:** `Application/Ports/IArchiveReader.cs`, `Application/UseCases/{ExtractArchive,ListArchive,TestArchive}.cs`, `Infrastructure/Zip/ZipArchiveReader.cs`; Test: correspondentes

**Interfaces:**
- Produces:
  - `record EncodedBlock(PooledBuffer Data, int UncompressedLength, Action<Memory<byte>>? Decrypt)`
  - `interface IArchiveReader : IAsyncDisposable { IReadOnlyList<ArchiveEntry> Entries { get; } ValueTask<BlockIndex?> ReadIndexAsync(ArchiveEntry e, CancellationToken ct); IAsyncEnumerable<EncodedBlock> ReadBlocksAsync(ArchiveEntry e, BlockIndex index, CancellationToken ct); Stream OpenEntry(ArchiveEntry e); }` (`OpenEntry` devolve o conteúdo descomprimido)
  - `interface IArchiveReaderFactory { IArchiveReader Open(string path, string? password); }`
  - `record ExtractRequest(string Archive, string Destination, string? Password = null, OverwritePolicy Overwrite = OverwritePolicy.Fail, int? Threads = null, IReadOnlyCollection<string>? Only = null)`
  - `ExtractArchive.ExecuteAsync(ExtractRequest, IProgress<ProgressInfo>?, Action<string>? warn, CancellationToken)`; `ListArchive.Execute(string archive)`; `TestArchive.ExecuteAsync(string archive, string? password, int? threads, IProgress<ProgressInfo>?, CancellationToken)`

Entradas com índice: blocos pelo `OrderedPipeline`, gravados em ordem num arquivo pré-alocado. Isso substitui a "gravação posicional" do spec, com o mesmo resultado. Sem índice: `Parallel.ForEachAsync` por entrada. CRC conferido antes do `Commit`. `TestArchive` é o mesmo fluxo gravando em `Stream.Null`.

- [ ] **Step 1:** Testes: ida e volta com o escritor da Task 4, com e sem índice; ZIP criado por `ZipArchive` e por `7z a -tzip`; índice corrompido cai no modo serial e extrai certo; byte alterado no dado → `CorruptArchive` e nenhum arquivo; entrada que produz mais que o declarado aborta; `../evil` → `UnsafePath`; `CON`, `a:b`, `x.` → `UnsafePath` no Windows; entradas duplicadas com política `Fail` → `DestinationExists`; entrada de link simbólico é ignorada com aviso; `Only` extrai a seleção; data e permissão Unix preservadas; cancelamento não deixa temporário.
- [ ] **Step 2:** FAIL. **Step 3:** Implementar (EOCD, Zip64, diretório central, nomes UTF-8 ou CP437 via `CodePagesEncodingProvider`). **Step 4:** PASS. Commit `feat: zip reader and extract, list, test`.

### Task 8: Volumes

**Files:** `Infrastructure/Volumes/{VolumeWriteStream,VolumeReadStream}.cs`, factories de writer e reader; Test: `Infrastructure.Tests/VolumeTests.cs`

**Interfaces:**
- Produces: `VolumeOutputFile(string basePath, long volumeSize, OverwritePolicy) : IOutputFile`, cujo `Stream` é um `VolumeWriteStream`; `VolumeReadStream(string firstPart)`, `Stream` com seek. A factory de leitura usa volumes quando o caminho termina em `.001`.

- [ ] **Step 1:** Testes: bytes iguais atravessando fronteiras de parte; `Commit` renomeia `.001` por último; sem `Commit` não sobra nada; `Overwrite_RemovesStaleHigherParts`; existente com `Fail` → `DestinationExists`; `MissingMiddlePart_Throws_CorruptArchive` com o nome da parte na mensagem e sem saída; interop: `7z t x.zip.001` sai com 0, e extraímos o que `7z a -tzip -v64k` gera.
- [ ] **Step 2:** FAIL. **Step 3:** Implementar. **Step 4:** PASS. Commit `feat: split volumes`.

### Task 9: AES-256

**Files:** `Infrastructure/Crypto/{WinZipAes,AesCtr}.cs`, mudanças no escritor e no leitor ZIP; Test: `Infrastructure.Tests/AesTests.cs`, interop

**Interfaces:**
- Produces: `AesCtr(byte[] key)` com `void Transform(Span<byte> data, long streamOffset)`, seguro entre threads; `WinZipAes.Derive(string password, ReadOnlySpan<byte> salt) → (byte[] EncryptionKey, byte[] MacKey, byte[] Verifier)`.

Método 99, extra `0x9901` (versão 2, `AE`, força 3, método real). PBKDF2-SHA1, 1.000 iterações, salt de 16 bytes. Dados: salt, verificador (2), cifrado, HMAC-SHA1 truncado (10). Contador de 16 bytes little-endian começando em 1. CRC gravado como 0. O índice conta só os bytes deflate.

- [ ] **Step 1:** Testes: `Ctr_SplitTransform_EqualsSingleTransform` com cortes não múltiplos de 16; ida e volta com índice em paralelo; senha errada → `WrongPassword`; senha ausente → `WrongPassword`; um byte alterado → `CorruptArchive` e nenhum arquivo; interop nos dois sentidos com `7z -mem=AES256 -ptest-password`, incluindo combinado com volumes.
- [ ] **Step 2:** FAIL. **Step 3:** Implementar; CTR sobre `Aes.EncryptEcb` em lotes. `// ponytail:` cifra no gravador, mover para os workers se o benchmark mostrar gargalo. **Step 4:** PASS. Commit `feat: AES-256 encryption`.

### Task 10: Leitura de ZipCrypto e Deflate64

**Files:** `Infrastructure/Crypto/ZipCryptoStream.cs`, `Infrastructure/Zip/Deflate64Reader.cs`; Test: interop

**Interfaces:**
- Consumes: `IArchiveReader.OpenEntry`.
- Produces: nada novo; `OpenEntry` passa a atender os dois casos.

- [ ] **Step 1:** Testes com arquivos gerados na hora pelo 7-Zip: `-mem=ZipCrypto -ptest-password` (senha certa extrai; errada → `WrongPassword`); `-mm=Deflate64` com 3 MiB extrai, também a partir de volumes; Deflate64 com senha → `UnsupportedFeature`.
- [ ] **Step 2:** FAIL. **Step 3:** ZipCrypto conforme APPNOTE 6.1 (byte de conferência: CRC, ou hora DOS quando bit 3). Deflate64 via `ZipArchive` sobre um fluxo próprio por entrada. **Step 4:** PASS. Commit `feat: read ZipCrypto and Deflate64`.

### Task 11: CLI, protocolo e AOT

**Files:** `src/Turbozip.Cli/*.cs`, `ci.yml`, `README.md`; Test: `IntegrationTests/CliTests.cs` (executam o processo)

**Interfaces:**
- Consumes: os quatro casos de uso.
- Produces (o NuGet depende disto):
  - `compress <inputs...> -o <zip> [--level] [--threads] [--block-size] [--volume-size] [--encrypt] [--overwrite|--skip-existing] [--json] [--password-stdin]`
  - `extract <zip> -d <dir> [--threads] [--include <name>...] [--overwrite|--skip-existing] [--json] [--password-stdin]`; `list <zip> [--json]`; `test <zip> [--json] [--password-stdin]`
  - Códigos de saída: 0 sucesso, 1 falha (inclui `DestinationExists`, `UnsupportedFeature`, `UnsafePath`), 2 uso, 3 senha errada, 4 corrompido, 5 cancelado.
  - Stdin: com `--password-stdin`, a primeira linha é a senha; depois, a linha `cancel` cancela.
  - Stdout com `--json`, um objeto por linha, todos com `"v":1` e `"type"`: `start{totalBytes}`, `progress{bytes,totalBytes,entry,bytesPerSecond}`, `entry{name,size,compressedSize,modified,encrypted}`, `warning{message}`, `error{code,message}`, `done{elapsedMs}`. `code` é o `ErrorCode` em camelCase. Progresso no máximo a cada 100 ms. JSON por source generator.

Sem `--json`, progresso em stderr. Sem `--password-stdin`, senha pedida sem eco quando necessária.

- [ ] **Step 1:** Testes: ida e volta pela CLI; sequência `start`…`done` válida; cada código de saída; `cancel` por stdin → saída 5 sem arquivos; nenhuma opção aceita a senha como argumento; erro inesperado sai 1 com evento `error`, sem stack trace.
- [ ] **Step 2:** FAIL. **Step 3:** Implementar; Ctrl+C aciona o mesmo cancelamento. **Step 4:** PASS.
- [ ] **Step 5:** Teste `Over4GiB_RoundTrips_And_SevenZipAccepts` com arquivo esparso de 4,1 GiB, categoria `Large`, rodando no CI só no Linux.
- [ ] **Step 6:** CI publica `win-x64` e `linux-x64` com AOT sem avisos de trim e roda `CliTests` contra o binário publicado (`TURBOZIP_EXE`).
- [ ] **Step 7:** README com uso e os avisos do spec: nomes visíveis com senha, PBKDF2 fraco, banco em uso sem garantia de consistência. Commit `feat: command line interface`.
