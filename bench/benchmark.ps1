<#
.SYNOPSIS
  Compara o zipflare com o 7-Zip (ZIP, nível padrão) no mesmo arquivo.
.DESCRIPTION
  Mede tempo, tamanho e pico de memória ao comprimir e extrair, e confere a integridade.
  Não use o computador enquanto ele roda.
.EXAMPLE
  .\bench\benchmark.ps1 -InputFile D:\dados\banco.db -SampleGB 10
#>
param(
    [Parameter(Mandatory)] [string] $InputFile,
    # Usa só o começo do arquivo. 0 = arquivo inteiro.
    [double] $SampleGB = 10,
    [int] $Runs = 3,
    # Mede só estas; o relatório de comparação só sai com as duas.
    [ValidateSet('zipflare', '7-Zip')] [string[]] $Only = @('zipflare', '7-Zip'),
    # Espaço livre: 1,5x o arquivo inteiro, ou 2,5x uma amostra. Use o disco que você quer medir.
    [string] $WorkDir,
    # Executável a medir. Sem isso, é publicado aqui (JIT, sem AOT: a máquina não tem o linker C++).
    [string] $Zipflare,
    [string] $SevenZip = 'C:\Program Files\7-Zip\7z.exe'
)
$ErrorActionPreference = 'Stop'
# No Windows PowerShell 5.1, $PSScriptRoot vem vazio nos valores padrão de param().
if (-not $WorkDir) { $WorkDir = Join-Path $PSScriptRoot 'out\work' }

function Format-Argument([string] $value) { '"' + $value + '"' }

function Measure-Tool([string] $exe, [string[]] $arguments) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $process = Start-Process -FilePath $exe -ArgumentList ($arguments | ForEach-Object { Format-Argument $_ }) `
        -PassThru -NoNewWindow -RedirectStandardOutput (Join-Path $WorkDir 'stdout.log') `
        -RedirectStandardError (Join-Path $WorkDir 'stderr.log')
    $null = $process.Handle   # sem isto o ExitCode volta vazio
    $peak = 0
    while (-not $process.WaitForExit(200)) {
        $process.Refresh()
        $peak = [Math]::Max($peak, $process.PeakWorkingSet64)
    }
    $clock.Stop()
    if ($process.ExitCode -ne 0) { throw "$exe $arguments saiu com código $($process.ExitCode)" }
    [pscustomobject]@{ Seconds = $clock.Elapsed.TotalSeconds; PeakMB = $peak / 1MB }
}

# Lê o arquivo antes de cada medição para todas partirem do mesmo estado do cache.
function Read-Warmup([string] $path) {
    $stream = [IO.File]::OpenRead($path)
    try { $stream.CopyTo([IO.Stream]::Null, 4MB) } finally { $stream.Dispose() }
}

function Get-Median([double[]] $values) {
    $sorted = @($values | Sort-Object)
    ($sorted[[int][Math]::Floor(($sorted.Count - 1) / 2)] + $sorted[[int][Math]::Floor($sorted.Count / 2)]) / 2
}

$InputFile = (Resolve-Path -LiteralPath $InputFile).Path
New-Item -ItemType Directory -Force $WorkDir | Out-Null
$WorkDir = (Resolve-Path -LiteralPath $WorkDir).Path

$size = (Get-Item -LiteralPath $InputFile).Length
if ($SampleGB -gt 0) { $size = [Math]::Min($size, [long]($SampleGB * 1GB)) }
$free = (New-Object IO.DriveInfo ([IO.Path]::GetPathRoot($WorkDir))).AvailableFreeSpace
# Sem cópia de amostra, só o ZIP e o arquivo extraído ocupam espaço.
$factor = if ($size -lt (Get-Item -LiteralPath $InputFile).Length) { 2.5 } else { 1.5 }
if ($free -lt $size * $factor) { throw "Espaço insuficiente em ${WorkDir}: precisa de $([Math]::Ceiling($size * $factor / 1GB)) GB." }

if (-not $Zipflare -and $Only -contains 'zipflare') {
    $publish = Join-Path $PSScriptRoot 'out\zipflare'
    dotnet publish (Join-Path $PSScriptRoot '..\src\Zipflare.Cli') -c Release -r win-x64 --self-contained `
        -p:PublishAot=false -o $publish --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'Falha ao publicar o zipflare.' }
    $Zipflare = Join-Path $publish 'zipflare.exe'
}

$sample = $InputFile
if ($size -lt (Get-Item -LiteralPath $InputFile).Length) {
    $sample = Join-Path $WorkDir 'sample.bin'
    Write-Host "Copiando amostra de $([Math]::Round($size / 1GB, 2)) GB..."
    $from = [IO.File]::OpenRead($InputFile); $to = [IO.File]::Create($sample)
    try {
        $buffer = New-Object byte[] (4MB); $left = $size
        while ($left -gt 0) {
            $read = $from.Read($buffer, 0, [Math]::Min($buffer.Length, $left))
            if ($read -eq 0) { break }
            $to.Write($buffer, 0, $read); $left -= $read
        }
    } finally { $from.Dispose(); $to.Dispose() }
}
$hash = (Get-FileHash -LiteralPath $sample).Hash
$entry = [IO.Path]::GetFileName($sample)

$tools = @(
    @{ Name = 'zipflare'; Exe = $Zipflare
       Compress = { param($zip) @('compress', $sample, '-o', $zip) }
       Extract = { param($zip, $dir) @('extract', $zip, '-d', $dir) } }
    @{ Name = '7-Zip'; Exe = $SevenZip
       Compress = { param($zip) @('a', '-tzip', '-bso0', '-bsp0', $zip, $sample) }
       Extract = { param($zip, $dir) @('x', '-bso0', '-bsp0', "-o$dir", $zip) } }
)

$tools = @($tools | Where-Object { $Only -contains $_.Name })

$results = foreach ($run in 1..$Runs) {
    # Alterna quem começa, para aquecimento térmico não favorecer sempre o mesmo.
    $order = @($tools)
    if (-not ($run % 2)) { [array]::Reverse($order) }
    foreach ($tool in $order) {
        $zip = Join-Path $WorkDir "$($tool.Name).zip"
        $dir = Join-Path $WorkDir "$($tool.Name)-out"
        Remove-Item -LiteralPath $zip, $dir -Recurse -Force -ErrorAction SilentlyContinue

        Write-Host "[$run/$Runs] $($tool.Name): comprimindo"
        Read-Warmup $sample
        $compress = Measure-Tool $tool.Exe (& $tool.Compress $zip)

        Write-Host "[$run/$Runs] $($tool.Name): extraindo"
        Read-Warmup $zip
        $extract = Measure-Tool $tool.Exe (& $tool.Extract $zip $dir)

        if ((Get-FileHash -LiteralPath (Join-Path $dir $entry)).Hash -ne $hash) { throw "$($tool.Name): arquivo extraído difere do original" }
        if ($tool.Name -eq 'zipflare') { $null = Measure-Tool $SevenZip @('t', '-bso0', '-bsp0', $zip) }

        [pscustomobject]@{
            Tool = $tool.Name; Run = $run
            CompressSeconds = $compress.Seconds; CompressPeakMB = $compress.PeakMB
            ExtractSeconds = $extract.Seconds; ExtractPeakMB = $extract.PeakMB
            ZipBytes = (Get-Item -LiteralPath $zip).Length
        }
        Remove-Item -LiteralPath $zip, $dir -Recurse -Force
    }
}

$summary = foreach ($tool in $tools) {
    $mine = @($results | Where-Object Tool -eq $tool.Name)
    [pscustomobject]@{
        Ferramenta = $tool.Name
        'Comprimir (s)' = [Math]::Round((Get-Median $mine.CompressSeconds), 1)
        'Comprimir (MB/s)' = [Math]::Round($size / 1MB / (Get-Median $mine.CompressSeconds))
        'Extrair (s)' = [Math]::Round((Get-Median $mine.ExtractSeconds), 1)
        'ZIP (% do original)' = [Math]::Round(100 * (Get-Median $mine.ZipBytes) / $size, 2)
        'Pico de memória (MB)' = [Math]::Round(($mine.CompressPeakMB + $mine.ExtractPeakMB | Measure-Object -Maximum).Maximum)
    }
}

$cpu = (Get-CimInstance Win32_Processor | Select-Object -First 1)
$report = @(
    "# Benchmark $(Get-Date -Format 'yyyy-MM-dd HH:mm')"
    "$($cpu.Name.Trim()), $($cpu.NumberOfCores) núcleos / $($cpu.NumberOfLogicalProcessors) threads"
    "Entrada: $([Math]::Round($size / 1GB, 2)) GB, $Runs rodadas (mediana). Pasta de trabalho: $WorkDir"
    ($summary | Format-Table -AutoSize | Out-String)
)
if ($tools.Count -eq 2) {
    $report += @(
        "Velocidade de compressão: $([Math]::Round($summary[1].'Comprimir (s)' / $summary[0].'Comprimir (s)', 2))x a do 7-Zip (meta: 5x ou limitado pelo disco)"
        "Tamanho: $([Math]::Round(100 * ($summary[0].'ZIP (% do original)' / $summary[1].'ZIP (% do original)' - 1), 2))% em relação ao 7-Zip (meta: no máximo +5%)"
        "Pico de memória do zipflare: $($summary[0].'Pico de memória (MB)') MB (meta: abaixo de 1024)"
    )
}
$report
$file = Join-Path $PSScriptRoot "out\result-$(Get-Date -Format 'yyyyMMdd-HHmmss').md"
New-Item -ItemType Directory -Force (Split-Path $file) | Out-Null
$report | Set-Content -LiteralPath $file -Encoding UTF8
if ($sample -ne $InputFile) { Remove-Item -LiteralPath $sample }
Write-Host "Salvo em $file"
