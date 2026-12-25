# Release e benchmark do Turbozip: plano de implementação

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** uma tag `v*` gera os binários AOT da CLI e da GUI, os checksums, a release no GitHub e o pacote `Turbozip.Client` no GitHub Packages; depois, o benchmark contra o 7-Zip é medido com o binário publicado.

**Architecture:** o `ci.yml` vira também um workflow reutilizável que recebe a versão; o `release.yml` o chama e acrescenta um job que monta os arquivos e publica. Em pull requests que mexem nos workflows, o `release.yml` roda inteiro sem publicar.

**Tech Stack:** GitHub Actions, .NET 10, Native AOT, GitHub Packages (NuGet), `gh`.

**Spec:** `docs/superpowers/specs/2026-12-23-turbozip-design.md` (seções 3, 12, 13 e 14, etapa 5)

## Global Constraints

- Tag `v*`: binários AOT de CLI e GUI, checksums, release no GitHub e publicação NuGet.
- NuGet vai para `https://nuget.pkg.github.com/douglas-dos-santos-farias/index.json`, e não para o NuGet.org (decisão do usuário; substitui a "chave da API" da seção 13).
- O repositório continua privado. Licença MIT.
- Alvos: `win-x64` e `linux-x64`. O Linux é compilado em `ubuntu-22.04` (glibc 2.35).
- Nível de compressão padrão: 6. Não muda.
- Nenhuma dependência nova.
- Benchmark fica fora do CI. Avisar o usuário e esperar antes de rodá-lo.
- Push, PR, merge, tag e download de arquivo da release: só com o ok do usuário.

## Review Focus

- Re-execução depois de falha parcial (pacote já enviado, release não criada): a re-execução termina sem erro (`--skip-duplicate`, Tarefa 3).
- Tag fora do formato (`v1`, `v0.1`, `vteste`): falha antes de compilar (Tarefa 3).
- Tag num commit que não está na `main`: falha antes de compilar (Tarefa 3).
- Executável Linux sem permissão de execução depois de passar por artifact: o `.tar.gz` o entrega executável (Tarefa 3).
- Consumidor sem token recebe 401 no restore: o README diz como configurar (Tarefa 4).

---

### Task 1: Versão do pacote vinda de fora e vínculo com o repositório

**Files:**
- Modify: `src/Turbozip.Client/Turbozip.Client.csproj`
- Modify: `tests/Turbozip.Client.Smoke/Turbozip.Client.Smoke.csproj`

**Interfaces:**
- Produces: `-p:Version=X` no pack define a versão do pacote; `-p:TurbozipVersion=X` no smoke escolhe a versão consumida (padrão `0.1.0`).

- [ ] **Step 1: Empacotar uma versão de teste e ver o smoke falhar**

Pré-requisito: `artifacts/bin/win-x64/turbozip.exe` e `artifacts/bin/linux-x64/turbozip`, publicados com `dotnet publish src/Turbozip.Cli -c Release -r <rid> --self-contained -p:PublishAot=false -p:PublishSingleFile=true -o artifacts/bin/<rid>` (sem linker C++ local).

```powershell
dotnet pack src/Turbozip.Client -c Release -p:Version=0.1.1-local "-p:TurbozipBinaries=$PWD/artifacts/bin" -o artifacts/nuget
```
```powershell
dotnet run --project tests/Turbozip.Client.Smoke -c Release -f net10.0 -p:TurbozipVersion=0.1.1-local
```
Expected: FAIL. O smoke pede `0.1.0` fixo (NU1102, ou restaura a `0.1.0` se ela ainda estiver no feed local; apague `artifacts/nuget` antes para ver a falha).

- [ ] **Step 2: Implementar**

No smoke: `<TurbozipVersion Condition="'$(TurbozipVersion)' == ''">0.1.0</TurbozipVersion>` e `Version="$(TurbozipVersion)"` no `PackageReference`.
No cliente: `<RepositoryUrl>https://github.com/douglas-dos-santos-farias/Turbozip</RepositoryUrl>` e `<RepositoryType>git</RepositoryType>`.

- [ ] **Step 3: Verificar**

Repita os dois comandos do Step 1. Expected: o smoke imprime `ok`.

```powershell
tar -xOf artifacts/nuget/Turbozip.Client.0.1.1-local.nupkg Turbozip.Client.nuspec
```
Expected: `<version>0.1.1-local</version>` e `<repository type="git" url="https://github.com/douglas-dos-santos-farias/Turbozip"`.

- [ ] **Step 4: Commit** `build: package version and repository come from the release`

---

### Task 2: `ci.yml` reutilizável com versão

**Files:**
- Modify: `.github/workflows/ci.yml`

**Interfaces:**
- Consumes: `TurbozipVersion` (Tarefa 1).
- Produces: `workflow_call` com a entrada `version` (string, opcional, padrão `''`); artifacts `cli-{rid}`, `gui-{rid}`, `nuget`, com os binários e o pacote nessa versão.

- [ ] **Step 1: Acrescentar o gatilho**

```yaml
  workflow_call:
    inputs:
      version:
        type: string
        default: ''
```

- [ ] **Step 2: Passar a versão**

Nos dois `dotnet publish` do job `build` e no `dotnet pack`, acrescente `${{ inputs.version && format('-p:Version={0}', inputs.version) || '' }}`. Nos `dotnet run`/`publish` do smoke (jobs `package` e `package-linux`), o mesmo com `-p:TurbozipVersion={0}`. Todos esses passos ganham `shell: bash` (o PowerShell quebra `-p:Version=1.2.3` sem aspas), e `$env:GITHUB_WORKSPACE` vira `$GITHUB_WORKSPACE`.

- [ ] **Step 3: Commit** `ci: reusable workflow with a version input`

A verificação é o CI do PR: sem `version`, tudo passa como hoje.

---

### Task 3: `release.yml`

**Files:**
- Create: `.github/workflows/release.yml`

**Interfaces:**
- Consumes: `ci.yml` via `uses: ./.github/workflows/ci.yml` com `version`.
- Produces: artifact `dist` (sempre); release e pacote (só em tag).

- [ ] **Step 1: Escrever o workflow**

```yaml
name: Release

on:
  push:
    tags: ['v*']
  # Everything but the publishing, when the release itself changes.
  pull_request:
    paths: ['.github/workflows/**']

permissions:
  contents: read

jobs:
  version:
    runs-on: ubuntu-22.04
    outputs:
      value: ${{ steps.version.outputs.value }}
    steps:
      - uses: actions/checkout@v4
        with:
          fetch-depth: 0
      - id: version
        run: |
          if [[ "$GITHUB_REF_TYPE" == tag ]]; then
            v="${GITHUB_REF_NAME#v}"
            [[ "$v" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$ ]] || { echo "Tag $GITHUB_REF_NAME: use vX.Y.Z or vX.Y.Z-suffix"; exit 1; }
            git merge-base --is-ancestor "$GITHUB_SHA" origin/main || { echo "Tag $GITHUB_REF_NAME is not on main"; exit 1; }
          else
            v="0.0.0-dev.$GITHUB_RUN_NUMBER"
          fi
          echo "value=$v" >> "$GITHUB_OUTPUT"

  ci:
    needs: version
    uses: ./.github/workflows/ci.yml
    with:
      version: ${{ needs.version.outputs.value }}

  release:
    needs: [version, ci]
    runs-on: ubuntu-22.04
    permissions:
      contents: write
      packages: write
    env:
      VERSION: ${{ needs.version.outputs.value }}
      GH_TOKEN: ${{ github.token }}
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: 10.0.x
      - uses: actions/download-artifact@v4
        with:
          path: in
      - name: Assemble
        run: |
          mkdir dist
          chmod +x in/cli-linux-x64/turbozip in/gui-linux-x64/turbozip-gui
          in/cli-linux-x64/turbozip --version | grep -F "$VERSION"
          for d in in/cli-* in/gui-*; do cp LICENSE "$d/"; rm -f "$d"/*.pdb "$d"/*.dbg; done
          (cd in/cli-win-x64 && zip -r "../../dist/turbozip-cli-$VERSION-win-x64.zip" .)
          (cd in/gui-win-x64 && zip -r "../../dist/turbozip-gui-$VERSION-win-x64.zip" .)
          tar -czf "dist/turbozip-cli-$VERSION-linux-x64.tar.gz" -C in/cli-linux-x64 .
          tar -czf "dist/turbozip-gui-$VERSION-linux-x64.tar.gz" -C in/gui-linux-x64 .
          cp in/nuget/*.nupkg dist/
          (cd dist && sha256sum * > SHA256SUMS && cat SHA256SUMS)
          tar -tvzf "dist/turbozip-cli-$VERSION-linux-x64.tar.gz" | grep -E '^-rwx.* \./turbozip$'
      - uses: actions/upload-artifact@v4
        with:
          name: dist
          path: dist/
          if-no-files-found: error
      # First the package: --skip-duplicate makes a re-run safe, and the release only shows up complete.
      - if: github.ref_type == 'tag'
        run: dotnet nuget push "dist/*.nupkg" --source "https://nuget.pkg.github.com/${{ github.repository_owner }}/index.json" --api-key "$GH_TOKEN" --skip-duplicate
      - if: github.ref_type == 'tag'
        run: |
          pre=""; [[ "$VERSION" == *-* ]] && pre=--prerelease
          gh release create "$GITHUB_REF_NAME" dist/* --verify-tag --generate-notes $pre
```

- [ ] **Step 2: Commit** `ci: release on v* tags`

- [ ] **Step 3: Ensaio no PR (com o ok para push e PR)**

Expected: no workflow `Release`, `version`, `ci` e `release` passam; os dois passos de publicação aparecem como pulados; o artifact `dist` tem 4 arquivos compactados, 1 `.nupkg` e `SHA256SUMS`. Nenhuma release nem pacote criado (`gh release list` vazio).

---

### Task 4: Documentação

**Files:**
- Modify: `README.md`, `src/Turbozip.Client/README.md`

- [ ] **Step 1: README do pacote, seção "Instalação"**

Explicar: o feed é privado; é preciso um PAT (classic) com `read:packages`; o `dotnet add package` passa a funcionar depois de:

```powershell
dotnet nuget add source "https://nuget.pkg.github.com/douglas-dos-santos-farias/index.json" --name turbozip --username SEU_USUARIO --password SEU_TOKEN
```

No Linux, acrescentar `--store-password-in-clear-text`. Avisar para não versionar o `nuget.config` com o token. Em GitHub Actions de outro repositório, é preciso dar a ele acesso ao pacote.

- [ ] **Step 2: README da raiz**

Seção "Download": a release traz CLI e GUI para Windows e Linux (no Windows, extrair a pasta inteira da GUI); conferir com `sha256sum -c SHA256SUMS --ignore-missing` ou `Get-FileHash`. Seção "Publicar uma versão": `git tag vX.Y.Z` e `git push origin vX.Y.Z` a partir da `main`; nunca reutilizar uma versão (o feed manteria o pacote antigo). Remover as frases "ainda não foi publicada/publicado" **somente depois** da primeira release (Tarefa 5).

- [ ] **Step 3: Commit** `docs: install and release instructions`

---

### Task 5: Primeira release (depois do merge)

**Files:**
- Modify: `README.md` (frases "ainda não publicado")

- [ ] **Step 1: Pedir o ok** dizendo a tag (`v0.1.0`), o commit, e que ela cria a release e o pacote `Turbozip.Client 0.1.0`, ambos privados. Uma versão publicada não deve ser reaproveitada.

- [ ] **Step 2: Criar e enviar a tag**

```powershell
git tag v0.1.0 origin/main
```
```powershell
git push origin v0.1.0
```

- [ ] **Step 3: Verificar**

Run: `gh release view v0.1.0 --json assets --jq '.assets[].name'`
Expected: os 4 compactados, o `.nupkg` e `SHA256SUMS`.

Pedir ao usuário que confira a página do pacote: visibilidade privada e ligado ao repositório. O restore com PAT é feito por ele; o token não passa pela sessão.

- [ ] **Step 4: Atualizar o README e commit** `docs: first release published` (branch e PR com ok)

---

### Task 6: Benchmark com o binário AOT publicado

**Files:**
- Create: `docs/benchmark.md`
- Modify: `README.md` (um link)

**Interfaces:**
- Consumes: `turbozip-cli-0.1.0-win-x64.zip` da release; `bench/benchmark.ps1 -Turbozip <exe> -InputFile <arquivo> -SampleGB 0 -Runs 3`.

- [ ] **Step 1: Pedir o ok para baixar e rodar**

Informar o nome e o tamanho do asset, e que o benchmark usa a máquina toda por um bom tempo (arquivos `bench/out/tpch/tpch-sf30.sqlite` e `tpch-sf300.db`, este de 78 GB; 3 rodadas de cada ferramenta) e grava muitas vezes no SSD. Conferir o espaço livre antes. Esperar o usuário liberar o computador.

- [ ] **Step 2: Baixar, conferir o SHA-256 e extrair** em `bench/out/release/`

- [ ] **Step 3: Rodar** o script em segundo plano, uma entrada por vez.

Expected: o script confere o hash do extraído e o `7z t` do ZIP, e grava `bench/out/result-*.md`.

- [ ] **Step 4: Escrever `docs/benchmark.md`**

Máquina, versões (turbozip 0.1.0 AOT, 7-Zip), a tabela de cada entrada e cada critério da seção 3 (≥ 5× na compressão ou limitado pelo disco; tamanho ≤ +5%; pico < 1 GB) marcado como atingido ou não, com o número medido. Se o tamanho passar de +5%, registrar como aceito pelo usuário, sem propor outro nível padrão. Não comparar com as rodadas antigas (JIT, 1 rodada) como se fossem iguais.

- [ ] **Step 5: Commit** `docs: benchmark against 7-Zip` (branch e PR com ok)
