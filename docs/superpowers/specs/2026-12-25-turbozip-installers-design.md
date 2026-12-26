# Turbozip: design dos instaladores

> Itens marcados com **(proposta)** são escolhas minhas, ainda não confirmadas.

## 1. Intenção

Qualquer pessoa deve conseguir instalar o Turbozip no Windows e no Linux baixando um arquivo e abrindo-o. Hoje a release só traz `.zip` e `.tar.gz`, que é preciso extrair e colocar no PATH à mão.

## 2. Objetivos

- Um instalador com a GUI e a CLI para cada sistema: `setup.exe` no Windows, `.deb` e `.rpm` no Linux.
- Atalho para a GUI na área de trabalho (Windows).
- `turbozip` disponível em qualquer terminal, pelo PATH do sistema.
- Os artefatos atuais (`.zip`, `.tar.gz`, `.nupkg`) continuam iguais na release.

### Fora do escopo

- Script `install.sh`.
- **(proposta)** Abrir `.zip` com dois cliques e menu de contexto: a GUI ainda não lê argumentos.
- **(proposta)** Assinatura digital, winget, repositórios apt/dnf, atualização automática, ARM64 e macOS.
- **(proposta)** Ícone na área de trabalho do Linux: o GNOME não o mostra sem extensão, e um pacote não deve escrever na pasta pessoal dos usuários. A GUI aparece no menu de aplicativos.

### Seria um fracasso se

- Instalar ou desinstalar apagasse ou alterasse outra entrada do PATH.
- A desinstalação deixasse atalhos, arquivos do programa ou a entrada no PATH.
- Atualizar por cima duplicasse a entrada no PATH ou criasse uma segunda instalação.

## 3. Abordagens consideradas

| Abordagem | Ganho | Custo |
|---|---|---|
| **A. Inno Setup + nfpm (escolhida)** | Instala como qualquer programa; o Inno Setup já vem no runner; uma configuração gera `.deb` e `.rpm` | O nfpm é uma ferramenta a mais no build; outras distros seguem com o `.tar.gz` |
| B. Inno Setup + `install.sh` | Um arquivo para quase toda distro | Exige terminal; desinstalação e atualização por nossa conta |
| C. WiX (MSI) + nfpm | Implantação em empresas | Mais trabalho; versões novas do WiX cobram taxa de quem tem receita |

O usuário escolheu A: é o que uma pessoa comum espera ao baixar um programa.

## 4. Windows

`installer/turbozip.iss` gera `turbozip-<versão>-win-x64-setup.exe`.

- Exige administrador e instala para todos os usuários em `C:\Program Files\Turbozip`. Só x64.
- **(proposta)** GUI e bibliotecas na raiz; CLI em `bin\`. Só `bin\` entra no PATH, para que as DLLs da GUI não fiquem visíveis a outros programas.
- PATH do sistema (`HKLM`): acrescenta `bin\` no fim se ainda não estiver lá, preserva o tipo `REG_EXPAND_SZ` e avisa o Windows da mudança. A desinstalação remove só essa entrada. Terminais já abertos precisam ser reabertos.
- Atalho no menu Iniciar sempre; na área de trabalho por uma opção que já vem marcada **(proposta)**.
- `AppId` fixo: uma versão nova atualiza a anterior.
- **(proposta)** Assistente em inglês e português do Brasil, conforme o idioma do Windows. A GUI continua em inglês.

## 5. Linux

`installer/nfpm.yaml` gera `turbozip-<versão>-linux-x64.deb` e `.rpm`.

- `/usr/bin/turbozip`: a CLI.
- `/usr/lib/turbozip/`: a GUI e suas bibliotecas, com um link em `/usr/bin/turbozip-gui`.
- `/usr/share/applications/turbozip.desktop` e o ícone de 256 px, extraído do `.ico` atual.
- glibc 2.34 ou mais nova, medida nos binários da v0.1.0: Ubuntu 22.04, Debian 12, Fedora 35, RHEL 9 e posteriores.
- Dependências declaradas: glibc e as bibliotecas de X11 e fontconfig que a GUI carrega.
- **(proposta)** `InvariantGlobalization` na GUI, como já é na CLI. Sem isso, o pacote dependeria da ICU, cujo nome muda a cada versão do Debian e do Ubuntu. A GUI já formata números e datas de modo invariante.

## 6. Build e release

- Os instaladores usam os mesmos binários dos artefatos `cli-*` e `gui-*` do CI, sem recompilar.
- Um job no Windows gera e testa o `setup.exe`; um no Linux gera e testa os pacotes. O job `release` depende dos dois e inclui os arquivos em `dist/` e no `SHA256SUMS`.
- O workflow de release também roda, sem publicar, em PRs que mudem `installer/`.
- O nfpm é baixado em versão fixa e conferido por SHA-256.
- Versões com sufixo (`1.0.0-rc.1`) devem funcionar nos três formatos e ordenar antes da versão final nos pacotes Linux.

## 7. Verificação

- **Windows, no runner:** instalação silenciosa; `turbozip --version` pelo PATH lido do registro; atalhos existem; a GUI instalada abre e fica aberta; instalar de novo não duplica o PATH; após desinstalar, o PATH é idêntico ao inicial e não sobra nada.
- **Linux, em contêineres:** Ubuntu 22.04 e Debian 12 com `.deb`; Fedora atual e um derivado do RHEL 9 com `.rpm`. Instalar pelo gerenciador de pacotes, rodar `turbozip --version`, abrir a GUI com `xvfb` e remover.
- **À mão, antes da release:** o assistente e o atalho num Windows real.

## 8. Documentação

O README passa a recomendar os instaladores, com os comandos `apt install ./...` e `dnf install ./...`, e explica o aviso do Windows para programas sem assinatura.

## 9. Pendência do usuário

O repositório é privado. Para qualquer pessoa baixar os instaladores, ele precisa ficar público. Isso não bloqueia a construção e só será feito com a autorização do usuário.
