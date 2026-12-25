# Turbozip.Client

Controla o executável Turbozip (ZIP paralelo, Zip64, AES-256, volumes) a partir de .NET Framework 4.6.2+, .NET Core e .NET 5+. O pacote leva os executáveis `win-x64` e `linux-x64` e os copia para `turbozip/{rid}/` na saída e na publicação.

## Instalação

O pacote está no GitHub Packages, num feed privado. Crie um token pessoal (classic) com `read:packages` e cadastre o feed uma vez:

```
dotnet nuget add source "https://nuget.pkg.github.com/douglas-dos-santos-farias/index.json" --name turbozip --username SEU_USUARIO --password SEU_TOKEN
dotnet add package Turbozip.Client
```

No Linux, acrescente `--store-password-in-clear-text` ao primeiro comando. Não versione um `nuget.config` com o token. O GitHub Actions de outro repositório precisa receber acesso ao pacote.

## Uso

```csharp
using Turbozip.Client;

var client = new TurbozipClient();
var progress = new Progress<TurbozipProgress>(p => Console.WriteLine($"{p.ProcessedBytes} de {p.TotalBytes}"));
using var cancel = new CancellationTokenSource(TimeSpan.FromHours(1));

var result = await client.CompressAsync(
    new[] { "dados.db" }, "dados.zip", new CompressOptions { Password = senha }, progress, cancel.Token);

foreach (var warning in result.Warnings)
    Console.WriteLine(warning);
```

Também há `ExtractAsync`, `TestAsync` e `ListAsync`. O que não for informado nas opções usa o padrão da linha de comando (nível 6, blocos de 1 MiB, uma thread por núcleo).

Fora de `win-x64` e `linux-x64`, ou para usar outro executável, defina `TurbozipClientOptions.ExecutablePath`.

No Linux o executável exige glibc 2.35 ou mais nova (Ubuntu 22.04+, Debian 12+); não roda em musl (Alpine). O cliente marca o arquivo como executável; se o processo não for o dono dele (contêiner com `USER`), marque na imagem: `RUN chmod +x /app/turbozip/linux-x64/turbozip`.

## Erros

| Exceção | Quando |
|---|---|
| `WrongPasswordException` | senha errada ou ausente |
| `CorruptArchiveException` | arquivo corrompido ou volume faltando |
| `DestinationExistsException` | o destino existe e `ExistingFiles` é `Fail` |
| `UnsupportedFeatureException` | recurso que o Turbozip não lê |
| `UnsafePathException` | uma entrada sairia da pasta de destino |
| `TurbozipUsageException` | opção fora dos limites |
| `TurbozipException` | base das anteriores e qualquer outra falha |
| `OperationCanceledException` | cancelamento |
| `ArgumentException` | senha vazia ou com quebra de linha, seleção vazia, linha de comando longa demais |
| `FileNotFoundException` | o executável não foi encontrado |

## Cancelamento

O `CancellationToken` pede a parada ao processo, que apaga os arquivos temporários. Se ele não sair em `CancelTimeout` (10 s por padrão), é encerrado e o cliente apaga os temporários. Um cancelamento que chega depois de a operação terminar não vira exceção: o resultado está no disco.

## Limitações

- Se o seu processo morrer, o `turbozip` já iniciado continua até terminar.
- No Windows a linha de comando tem cerca de 32 mil caracteres: para muitos arquivos, passe a pasta.
- Com um `ExecutablePath` de versão anterior a este pacote, uma morte forçada pode deixar os temporários no disco.
- Numa morte forçada no meio da troca de volumes com `Overwrite`, os volumes antigos podem ficar como `*.tmp`; o cliente não os apaga.

## Avisos sobre senha

- Os nomes dos arquivos continuam visíveis em um ZIP com senha.
- O WinZip AES-256 deriva a chave com apenas 1.000 iterações de PBKDF2: use uma senha longa e aleatória.
- Para gravar, a senha só pode ter caracteres ASCII imprimíveis, no máximo 99.
- A senha nunca vai na linha de comando: é enviada pela entrada padrão do processo.
