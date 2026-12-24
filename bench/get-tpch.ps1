<#
.SYNOPSIS
  Prepara os dois bancos TPC-H do benchmark: um SQLite (por linhas) e um DuckDB (colunar).
.DESCRIPTION
  Baixa bancos prontos de blobs.duckdb.org (7,6 GB e 78 GB) e converte o menor para SQLite.
  Precisa do DuckDB CLI no PATH (winget install DuckDB.cli).
.EXAMPLE
  .\bench\get-tpch.ps1
  .\bench\benchmark.ps1 -InputFile .\bench\out\tpch\tpch-sf30.sqlite -SampleGB 0 -Runs 1
#>
param([string] $Dir)
$ErrorActionPreference = 'Stop'
if (-not $Dir) { $Dir = Join-Path $PSScriptRoot 'out\tpch' }
if (-not (Get-Command duckdb -ErrorAction SilentlyContinue)) { throw 'DuckDB CLI não encontrado: winget install DuckDB.cli' }
New-Item -ItemType Directory -Force $Dir | Out-Null

# Baixa para .part e só renomeia no fim; rodar de novo continua de onde parou.
function Get-Database([string] $name) {
    $file = Join-Path $Dir $name
    if (Test-Path -LiteralPath $file) { return $file }
    curl.exe --fail --location --continue-at - --output "$file.part" "https://blobs.duckdb.org/data/$name"
    if ($LASTEXITCODE -ne 0) { throw "Falha ao baixar $name" }
    Move-Item -LiteralPath "$file.part" -Destination $file
    $file
}

$sqlite = Join-Path $Dir 'tpch-sf30.sqlite'
if (-not (Test-Path -LiteralPath $sqlite)) {
    $source = Get-Database 'tpch-sf30.db'
    Remove-Item -LiteralPath "$sqlite.part" -ErrorAction SilentlyContinue
    duckdb -bail -c "INSTALL sqlite; LOAD sqlite; ATTACH '$($source.Replace("'", "''"))' AS src (READ_ONLY); ATTACH '$("$sqlite.part".Replace("'", "''"))' AS dst (TYPE sqlite); COPY FROM DATABASE src TO dst;"
    if ($LASTEXITCODE -ne 0) { throw 'Falha ao converter para SQLite' }
    Move-Item -LiteralPath "$sqlite.part" -Destination $sqlite
}

$null = Get-Database 'tpch-sf300.db'
Get-ChildItem -LiteralPath $Dir -File | Select-Object Name, @{ n = 'GB'; e = { [Math]::Round($_.Length / 1GB, 1) } }
