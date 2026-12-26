# Turbozip: design dos instaladores, do menu de contexto e da associação de arquivo

> Itens marcados com **(proposta)** são escolhas minhas, ainda não confirmadas.

## 1. Intenção

Qualquer pessoa deve conseguir instalar o Turbozip no Windows e no Linux baixando um arquivo e abrindo-o. Hoje a release só traz `.zip` e `.tar.gz`, que é preciso extrair e colocar no PATH à mão. Depois de instalado, compactar e extrair deve estar a um clique direito no Explorer, como no 7-Zip e no WinRAR.

## 2. Objetivos

- Um instalador com a GUI e a CLI para cada sistema: `setup.exe` no Windows, `.deb` e `.rpm` no Linux.
- Atalho para a GUI na área de trabalho (Windows).
- `turbozip` disponível em qualquer terminal, pelo PATH do sistema.
- Submenu do Turbozip no menu de contexto do Explorer, para arquivos, pastas e `.zip` (Windows).
- Associação com `.zip` no Windows e no Linux, e uma opção para tornar o TurboZip o programa padrão.
- Os artefatos atuais (`.zip`, `.tar.gz`, `.nupkg`) continuam iguais na release.

### Fora do escopo

- Script `install.sh`.
- Menu principal do Windows 11: exige um pacote assinado por um certificado confiável. Fica para quando houver assinatura (ver 5.4).
- **(proposta)** Associar `.001`: a extensão é usada por outros programas. Os volumes abrem pelo menu de contexto.
- **(proposta)** Menu de contexto no Linux, envio por e-mail, extrair vários `.zip` de uma vez, menu no fundo de uma pasta ou na raiz de um disco.
- **(proposta)** Assinatura digital, winget, repositórios apt/dnf, atualização automática, ARM64 e macOS.
- **(proposta)** Ícone na área de trabalho do Linux: o GNOME não o mostra sem extensão, e um pacote não deve escrever na pasta pessoal dos usuários. A GUI aparece no menu de aplicativos.

### Seria um fracasso se

- Instalar ou desinstalar apagasse ou alterasse outra entrada do PATH.
- A desinstalação deixasse atalhos, itens de menu, arquivos do programa ou a entrada no PATH (a DLL do menu em uso pode esperar a reinicialização).
- O TurboZip virasse o padrão sem a pessoa escolher, ou a desinstalação deixasse o `.zip` sem abrir.
- O menu travasse ou derrubasse o Explorer.
- Um item do menu sobrescrevesse um arquivo sem uma escolha explícita.
- Atualizar por cima duplicasse a entrada no PATH ou criasse uma segunda instalação.

## 3. Abordagens consideradas

| Abordagem | Ganho | Custo |
|---|---|---|
| **A. Inno Setup + nfpm (escolhida)** | Instala como qualquer programa; o Inno Setup já vem no runner; uma configuração gera `.deb` e `.rpm` | O nfpm é uma ferramenta a mais no build; outras distros seguem com o `.tar.gz` |
| B. Inno Setup + `install.sh` | Um arquivo para quase toda distro | Exige terminal; desinstalação e atualização por nossa conta |
| C. WiX (MSI) + nfpm | Implantação em empresas | Mais trabalho; versões novas do WiX cobram taxa de quem tem receita |

O usuário escolheu A: é o que uma pessoa comum espera ao baixar um programa.

Para o lugar do menu no Windows 11:

| Abordagem | Ganho | Custo |
|---|---|---|
| **A. "Show more options" primeiro (escolhida)** | Sai já e sem custo | Um clique a mais no Windows 11 |
| B. Esperar a assinatura | Nasce no menu principal | Sem data |
| C. Certificado próprio | Menu principal já | Cada máquina passaria a confiar num certificado nosso |

Para construir o menu **(proposta)**:

| Abordagem | Ganho | Custo |
|---|---|---|
| **A. DLL com `IExplorerCommand`** | Recebe a seleção inteira, mostra o nome do arquivo e serve depois ao menu principal | Código nativo dentro do Explorer |
| B. Só chaves de registro | Sem DLL | Abre um processo por arquivo selecionado, não mostra o nome e não serve ao menu principal |

## 4. Windows

`installer/turbozip.iss` gera `turbozip-<versão>-win-x64-setup.exe`.

- Exige administrador e instala para todos os usuários em `C:\Program Files\Turbozip`. Só x64.
- **(proposta)** GUI e bibliotecas na raiz; CLI em `bin\`. Só `bin\` entra no PATH, para que as DLLs da GUI não fiquem visíveis a outros programas.
- PATH do sistema (`HKLM`): acrescenta `bin\` no fim se ainda não estiver lá, preserva o tipo `REG_EXPAND_SZ` e avisa o Windows da mudança. A desinstalação remove só essa entrada. Terminais já abertos precisam ser reabertos.
- Atalho no menu Iniciar sempre; na área de trabalho por uma opção que já vem marcada **(proposta)**.
- Associação com `.zip`: ver 5.5.
- `AppId` fixo: uma versão nova atualiza a anterior.
- **(proposta)** Assistente em inglês e português do Brasil, conforme o idioma do Windows. A GUI continua em inglês.

## 5. Menu de contexto (Windows)

### 5.1 Itens

Um submenu "TurboZip" (a grafia que a janela já usa), em português quando o Windows está em português e em inglês nos demais casos **(proposta)**.

| Seleção | Item | Ação |
|---|---|---|
| Qualquer outra | Adicionar ao arquivo... / Add to archive... | Abre a GUI na página de compressão com a seleção |
| | Compactar para "nome.zip" / Compress to "nome.zip" | Comprime na hora com as opções padrão |
| Um só `.zip` ou parte de volume | Abrir / Open | Abre a GUI no arquivo |
| | Extrair arquivos... / Extract files... | Pede a pasta de destino e extrai |
| | Extrair aqui / Extract here | Extrai na pasta do `.zip` |
| | Extrair para "nome\" / Extract to "nome\" | Extrai na pasta que a GUI já sugere |

- Seleções com vários itens, inclusive vários `.zip`, viram um único arquivo.
- "nome" segue a regra atual da GUI, aplicada ao primeiro item da seleção. A DLL calcula o caminho e o envia à GUI, para que o texto do menu e o resultado nunca discordem.
- Nomes longos são encurtados no menu. Itens que não são arquivos de verdade (bibliotecas, conteúdo de um ZIP aberto no Explorer) não mostram o submenu.

### 5.2 Comportamento da GUI

- A GUI passa a aceitar argumentos: caminhos soltos (usados por "Abrir com") se comportam como arquivos arrastados; uma opção por ação do menu.
- As ações imediatas usam as páginas atuais: mostram o progresso, permitem cancelar, pedem senha quando preciso e deixam o resultado na tela até a pessoa fechar.
- Ao compactar sobre um `.zip` que já existe, a GUI pergunta antes, como hoje. Se a pessoa recusar, fica na página de compressão.
- Ao extrair, um arquivo que já existe interrompe com erro, sem ser alterado; os já extraídos ficam. A pessoa volta à página do arquivo e escolhe pular ou sobrescrever, como hoje.
- Cada clique abre uma janela própria.
- Argumentos inválidos ou arquivos que sumiram aparecem como erro na janela, sem derrubar o programa.

### 5.3 DLL

- **(proposta)** Em C++, pequena e sem dependências: ela roda dentro do Explorer, onde não convém carregar o .NET. Não abre nem lê os arquivos selecionados, só olha os nomes, e nenhuma exceção sai dela.
- Só inicia `turbozip-gui.exe`, localizado ao lado dela. A seleção vai num arquivo temporário UTF-8, pois a linha de comando tem limite de tamanho; a GUI o apaga depois de ler.
- Registrada em `HKLM` pelo instalador, para `*` e `Directory`, por uma opção que já vem marcada. A desinstalação remove as chaves.
- O Explorer pode estar usando a DLL ao atualizar ou desinstalar. Nesse caso ela é trocada ou apagada na próxima reinicialização, sem fechar o Explorer.
- **Primeira coisa a validar na construção:** um submenu de `IExplorerCommand` registrado sem pacote aparece no menu clássico do Windows 10 e do 11. Se não aparecer, a mesma DLL implementa `IContextMenu` para o menu clássico.

### 5.4 Menu principal do Windows 11, depois

Com uma assinatura, um pacote de identidade passa a registrar a mesma DLL. Opção gratuita conhecida: SignPath Foundation, que exige reputação verificável do projeto. A assinatura da Microsoft não atende desenvolvedores individuais fora dos EUA e do Canadá.

### 5.5 Associação com `.zip` e programa padrão (Windows e Linux)

O Windows 10 e o 11 reservam a escolha do padrão à pessoa: o instalador associa o TurboZip e leva até a tela certa, mas não faz a troca sozinho.

- **Associar, no Windows:** o instalador registra um tipo próprio (descrição, ícone e comando de abrir) e o TurboZip em "Aplicativos padrão" e "Abrir com". Não altera o padrão atual de `.zip`.
- **Associar, no Linux:** o `.desktop` declara `application/zip`. O pacote não muda o padrão, que é de cada usuário. Se não houver outro programa para `.zip`, o sistema pode usar o TurboZip.
- **Tornar padrão, no instalador do Windows:** opção na última tela, desmarcada **(proposta)**, que abre as Configurações na conta de quem está usando o computador, e não na do administrador. Não aparece em instalação silenciosa.
- **Tornar padrão, na GUI (proposta):** botão "Make default for .zip" na tela inicial, porque o Linux não tem assistente e a pessoa pode decidir depois. No Windows, abre as Configurações; no Linux, usa `xdg-mime` para o usuário atual e informa o resultado. Só aparece quando o TurboZip foi instalado, pois a versão extraída do `.zip` não tem registro.
- **Tela aberta no Windows:** no 11 atualizado (21H2 e 22H2 com a atualização de abril de 2023, ou 23H2 em diante), a página do próprio TurboZip. No Windows 10 e em versões sem esse suporte, a página geral, com a instrução de procurar `.zip`.
- **Dois cliques** em um `.zip` abrem a GUI com o conteúdo do arquivo.
- **Desinstalar** remove só os registros do TurboZip. O Windows volta a oferecer os outros programas para `.zip`.

## 6. Linux

`installer/nfpm.yaml` gera `turbozip-<versão>-linux-x64.deb` e `.rpm`.

- `/usr/bin/turbozip`: a CLI.
- `/usr/lib/turbozip/`: a GUI e suas bibliotecas, com um link em `/usr/bin/turbozip-gui`.
- `/usr/share/applications/turbozip.desktop` e o ícone de 256 px, extraído do `.ico` atual. O `.desktop` declara `application/zip` (ver 5.5).
- glibc 2.34 ou mais nova, medida nos binários da v0.1.0: Ubuntu 22.04, Debian 12, Fedora 35, RHEL 9 e posteriores.
- Dependências declaradas: glibc e as bibliotecas de X11 e fontconfig que a GUI carrega.
- **(proposta)** `InvariantGlobalization` na GUI, como já é na CLI. Sem isso, o pacote dependeria da ICU, cujo nome muda a cada versão do Debian e do Ubuntu. A GUI já formata números e datas de modo invariante.

## 7. Build e release

- Os instaladores usam os mesmos binários dos artefatos `cli-*` e `gui-*` do CI, sem recompilar.
- A DLL do menu é compilada no CI do Windows e só entra no `setup.exe`: o `.zip` atual não muda.
- **Ordem:** dois PRs, primeiro os instaladores; depois os argumentos da GUI, o menu e a associação, que dependem deles, nos dois sistemas.
- Um job no Windows gera e testa o `setup.exe`; um no Linux gera e testa os pacotes. O job `release` depende dos dois e inclui os arquivos em `dist/` e no `SHA256SUMS`.
- O `setup.exe` e a DLL também podem ser gerados na máquina de quem desenvolve, com os mesmos arquivos do CI. Requisitos: Visual Studio Build Tools com a carga de trabalho C++ e Inno Setup 6. Os pacotes Linux são gerados com Docker. O README traz os comandos.
- O workflow de release também roda, sem publicar, em PRs que mudem `installer/`.
- O nfpm é baixado em versão fixa e conferido por SHA-256.
- Versões com sufixo (`1.0.0-rc.1`) devem funcionar nos três formatos e ordenar antes da versão final nos pacotes Linux.

## 8. Verificação

- **Windows, no runner:** instalação silenciosa; `turbozip --version` pelo PATH lido do registro; atalhos existem; a GUI instalada abre e fica aberta; instalar de novo não duplica o PATH; após desinstalar, o PATH é idêntico ao inicial e não sobra nada (a DLL do menu, se estiver em uso, some ao reiniciar).
- **Menu, no runner:** um teste cria o comando pelo CLSID registrado, confere os itens para cada tipo de seleção e aciona um deles com muitos arquivos, espaços e acentos nos nomes.
- **Associação, no runner e nos contêineres:** o TurboZip aparece registrado para `.zip`, o padrão anterior não muda ao instalar e os registros somem ao desinstalar. No Linux, também `xdg-mime` antes e depois do botão.
- **GUI:** testes dos argumentos e de cada ação, inclusive destino existente e senha.
- **Linux, em contêineres:** Ubuntu 22.04 e Debian 12 com `.deb`; Fedora atual e um derivado do RHEL 9 com `.rpm`. Instalar pelo gerenciador de pacotes, rodar `turbozip --version`, abrir a GUI com `xvfb` e remover.
- **À mão, antes da release:** o assistente, o atalho, o menu, tornar padrão, dois cliques e abrir um `.zip` após desinstalar, num Windows 11 real, e o menu num Windows 10 se houver um disponível.

## 9. Documentação

O README passa a recomendar os instaladores, com os comandos `apt install ./...` e `dnf install ./...`, e explica o aviso do Windows para programas sem assinatura, onde fica o menu no Windows 11 e como tornar o TurboZip o padrão.

## 10. Pendência do usuário

O repositório é privado. Para qualquer pessoa baixar os instaladores, ele precisa ficar público. Isso não bloqueia a construção e só será feito com a autorização do usuário.
