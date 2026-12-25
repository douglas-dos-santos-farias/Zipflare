# Turbozip: design da v1

> "Turbozip" é um codinome. O nome final está em aberto.
> Itens marcados com **(proposta)** são escolhas minhas, ainda não confirmadas.

## 1. Intenção

Compactar um `.db` de 200 GB com o 7-Zip levou 7 horas (cerca de 8 MB/s), porque o arquivo é processado por uma única thread e lido mais de uma vez. O Turbozip é uma alternativa open source, para qualquer pessoa usar, que comprime e extrai arquivos grandes usando todos os núcleos e lendo a entrada uma única vez.

## 2. Objetivos

- Compressão e extração multithread, com uma única leitura da entrada.
- Saída em ZIP (Zip64) padrão, que outras ferramentas abrem.
- Senha AES-256 e volumes `.zip.001`.
- CLI, GUI Avalonia (Windows e Linux) e pacote NuGet que controla o executável.
- .NET 10 Native AOT, com zlib.
- DDD, Clean Architecture, Clean Code e TDD.
- Repositório no GitHub com actions de build e release.

### Fora da v1

- Formato próprio (o encaixe fica pronto, ver 4).
- Extração de RAR, 7z e tar.gz. Criar RAR não é permitido em nenhuma versão.
- Retomada de operação interrompida.
- **(proposta)** Editar arquivo existente (adicionar ou remover entradas).
- Gravar Deflate64, e ler Deflate64 com senha. A ferramenta recusa o segundo com erro claro.
- **(proposta)** Integração com o menu de contexto e instaladores.
- **(proposta)** macOS.

### Seria um fracasso se

- Gerasse um `.zip` que o 7-Zip não abre.
- Consumisse memória proporcional ao tamanho do arquivo.
- Deixasse um resultado incompleto com nome de resultado pronto.

## 3. Critérios de sucesso **(proposta)**

Medidos na mesma máquina (8 núcleos ou mais, SSD NVMe), contra o 7-Zip gerando ZIP no nível padrão:

- Compressão pelo menos 5 vezes mais rápida, ou limitada pelo disco.
- Arquivo de saída no máximo 5% maior.
- Pico de memória abaixo de 1 GB com as configurações padrão.

Limite conhecido: deflate comprime bem menos que o LZMA2 do formato `.7z`. Quem hoje gera `.7z` terá arquivos maiores em troca da velocidade.

## 4. Abordagens consideradas

| Abordagem | Ganho | Custo |
|---|---|---|
| **A. ZIP com blocos independentes e índice (escolhida)** | Paralelismo e compatibilidade | Preso ao deflate; integridade por arquivo |
| B. Formato próprio + ZIP | Checksum por bloco, retomada, outros codecs | Dois leitores e dois escritores; exige instalar a ferramenta |
| C. Só formato próprio | Desenho mais limpo | Ninguém abre sem a ferramenta |

A foi escolhida porque, com zlib nos dois casos, o formato próprio quase não traria velocidade. O formato e o codec ficam atrás de interfaces na camada de aplicação, para uma v2.

## 5. Formato gerado

- ZIP, métodos Deflate e Store, nomes em UTF-8. Zip64 quando o tamanho ou a contagem exigir.
- Cada arquivo é dividido em blocos (padrão 1 MiB, **proposta**). Cada bloco é comprimido por um compressor novo, sem referência ao anterior, e termina alinhado em byte. A concatenação é um fluxo deflate válido.
- A escrita é sequencial, sem voltar atrás: CRC e tamanhos vão em *data descriptor*.
- O CRC do arquivo é obtido combinando os CRCs dos blocos.

### Índice de blocos

- Um por entrada com mais de um bloco, todos gravados após a última entrada e antes do diretório central. Ficam fora de qualquer entrada, portanto invisíveis na listagem, e não interrompem leitores que percorrem o ZIP em sequência. O primeiro teste deve confirmar que o 7-Zip aceita isso sem aviso.
- Um *extra field* próprio no diretório central aponta para ele.
- Contém versão, tamanho do bloco, tamanho comprimido de cada bloco e um CRC do próprio índice.
- Se estiver ausente, inválido ou divergir dos tamanhos da entrada (por exemplo, depois de outra ferramenta regravar o arquivo), a extração segue em modo serial.

### Senha

- WinZip AES-256, AE-2, usando `System.Security.Cryptography`.
- Na escrita, a cifra CTR e o HMAC rodam no gravador, em ordem. **(proposta)** Só paralelizar se o benchmark mostrar gargalo.
- Na extração, a decifragem é paralela por bloco e o HMAC é calculado na leitura, em ordem.
- Nomes de arquivos ficam visíveis. A derivação de chave do padrão (PBKDF2, 1.000 iterações) é fraca, e a documentação deve dizer isso.

### ZipCrypto

- Suportado na leitura, para abrir arquivos com a senha antiga do ZIP. **(proposta)** A ferramenta não grava ZipCrypto, que é quebrável, e sempre cria com AES-256.
- Implementação própria, pois o .NET 10 não a traz. A decifragem é sequencial por entrada e roda no estágio de leitura. Entradas diferentes seguem em paralelo.
- A conferência de senha do formato é de um byte só, então a confirmação final é o CRC.
- Testes de interoperabilidade com arquivos ZipCrypto gerados pelo 7-Zip.

### Deflate64

- Somente leitura, sem senha, usando o leitor que o `System.IO.Compression.ZipArchive` já traz, sobre o mesmo fluxo de volumes.
- Extração serial por entrada. Entradas diferentes seguem em paralelo, cada uma com seu próprio leitor.
- Teste de interoperabilidade com um arquivo Deflate64 gerado pelo 7-Zip.

### Volumes

- `nome.zip.001`, `.002`…: o `.zip` cortado em fatias de tamanho configurável. O índice e os deslocamentos não mudam.

## 6. Pipeline

**Compressão**

```
leitor → fila limitada → N compressores (deflate + CRC) → reordenação → gravador (AES, volumes)
```

**Extração com índice**

```
leitor (HMAC) → fila limitada → N descompressores → gravação posicional em arquivo pré-alocado
```

- O total de blocos em voo é limitado, o que fixa o teto de memória.
- Threads: padrão igual ao número de núcleos, configurável.
- Arquivos pequenos são um bloco cada, processados em paralelo entre si.
- Sem índice: paralelismo apenas entre entradas.
- CRC (ou HMAC) é conferido antes de o arquivo extraído receber o nome final.

### zlib

`DeflateStream` do .NET, que já usa zlib-ng no Windows e a zlib do sistema no Linux, sem binário nativo próprio. **Risco a verificar primeiro:** o desenho depende de `Flush()` alinhar o fluxo em byte sem encerrá-lo. Se um teste inicial mostrar que isso não se sustenta, a alternativa é P/Invoke direto na zlib-ng, atrás da mesma interface.

## 7. Segurança e erros

- Recusar caminhos que saiam da pasta de destino (*zip slip*), caminhos absolutos e links simbólicos que apontem para fora.
- Abortar se uma entrada produzir mais bytes que o declarado.
- **(proposta)** Arquivo de destino existente: erro por padrão, com opções para sobrescrever ou pular.
- Saída em arquivo temporário, renomeada ao final. Em volumes, o `.001` é renomeado por último. Erro ou cancelamento apagam os temporários.
- **(proposta)** Arquivo de entrada que não pode ser lido aborta a operação. Arquivo que muda de tamanho durante a leitura também.
- Entrada em uso por outro processo é aberta com leitura compartilhada. A consistência de um banco de dados em uso não é garantida, e a documentação deve dizer isso.
- Preservar data de modificação, pastas vazias e, no Linux, permissões Unix.
- **(proposta)** Na compressão, links simbólicos são ignorados com aviso, e o próprio arquivo de saída é excluído caso esteja dentro da pasta de entrada.

## 8. Arquitetura

| Projeto | Conteúdo |
|---|---|
| `Turbozip.Domain` | Arquivo, entrada, plano de blocos, índice, configurações, erros. Sem I/O. |
| `Turbozip.Application` | Casos de uso (comprimir, extrair, listar, testar), pipeline e portas. |
| `Turbozip.Infrastructure` | ZIP, deflate, AES, volumes, sistema de arquivos. |
| `Turbozip.Cli` | Executável Native AOT. |
| `Turbozip.Gui` | Avalonia com MVVM, usando a camada de aplicação no mesmo processo. |
| `Turbozip.Client` | Pacote NuGet. Não referencia o motor. |

Dependências apontam para o domínio. Um projeto de testes por camada, mais testes de integração. Padrões usados onde resolvem algo: portas e adaptadores, *strategy* para codec e formato, *pipeline* produtor e consumidor. Sem biblioteca de mediator ou de mapeamento. Código e identificadores em inglês.

## 9. CLI e protocolo

- Comandos: `compress`, `extract`, `list`, `test`. Análise com `System.CommandLine`.
- Opções: nível, threads, tamanho de bloco, tamanho de volume, senha, sobrescrita.
- Saída legível por padrão. Com `--json`, um objeto JSON por linha, com versão do protocolo: início, progresso (bytes, total, arquivo atual, velocidade), aviso, erro (código estável) e conclusão.
- Cancelamento: comando `cancel` na entrada padrão, além de Ctrl+C.
- Senha: pergunta interativa ou entrada padrão, nunca argumento.
- Códigos de saída distintos para sucesso, erro de uso, falha, senha errada, arquivo corrompido e cancelamento.

## 10. Pacote NuGet

- Alvo `netstandard2.0`, que atende .NET Framework 4.6.2+, .NET Core e .NET 5+.
- API assíncrona com opções tipadas, `IProgress<T>`, `CancellationToken` e exceções tipadas mapeadas dos códigos de erro.
- Cancelamento pede a parada pela entrada padrão e encerra o processo após um prazo, limpando os temporários.
- Inclui os executáveis `win-x64` e `linux-x64` **(proposta: arm64 depois)**, com um arquivo `.targets` para copiá-los também em projetos .NET Framework.

## 11. GUI

**(proposta)** Uma janela: arrastar arquivos ou um `.zip`, escolher destino e opções (nível, senha, volume), ver progresso, velocidade e tempo restante, e cancelar. Ao abrir um arquivo compactado, lista o conteúdo e permite extrair tudo ou a seleção.

## 12. Testes

- TDD no domínio e na aplicação.
- Ida e volta com arquivos vazios, menores que um bloco, múltiplos exatos do bloco e incompressíveis.
- Interoperabilidade no CI: o 7-Zip abre o que geramos (com senha, volumes e índice), e nós abrimos o que ele gera.
- Corrupção, truncamento, senha errada, volume faltando, *zip slip*, cancelamento.
- Zip64 com mais de 4 GB e mais de 65.535 entradas.
- Benchmark contra o 7-Zip, fora do CI comum.

## 13. GitHub e release

- Repositório público, licença MIT **(proposta)**.
- Build e testes em Windows e Linux a cada push na `main` e a cada pull request.
- Tag `v*`: binários AOT de CLI e GUI, checksums, release no GitHub e publicação no NuGet (a chave da API é cadastrada por você).

## 14. Ordem de construção

1. Teste do `Flush()` e repositório com CI.
2. Motor e CLI: ZIP paralelo, depois índice, senha e volumes.
3. Pacote NuGet.
4. GUI.
5. Release e benchmark.

## 15. Livre para quem implementa

Nomes internos, tamanho das filas e dos buffers, layout binário do índice, códigos numéricos de saída e detalhes visuais da GUI.
