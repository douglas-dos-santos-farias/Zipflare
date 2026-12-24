using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Turbozip.Client;

/// <summary>Runs the turbozip command line, one process per call. Safe to share between threads.</summary>
public sealed class TurbozipClient(TurbozipClientOptions? options = null)
{
    private readonly TurbozipClientOptions _options = options ?? new TurbozipClientOptions();

    public Task<TurbozipResult> CompressAsync(
        IEnumerable<string> inputs,
        string output,
        CompressOptions? options = null,
        IProgress<TurbozipProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new CompressOptions();
        return RunAsync(CommandLine.Compress(inputs, output, options), options.Password, progress, null, cancellationToken);
    }

    public Task<TurbozipResult> ExtractAsync(
        string archive,
        string destination,
        ExtractOptions? options = null,
        IProgress<TurbozipProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new ExtractOptions();
        return RunAsync(CommandLine.Extract(archive, destination, options), options.Password, progress, null, cancellationToken);
    }

    /// <summary>Reads every entry to the end, checking it, without writing anything.</summary>
    public Task<TurbozipResult> TestAsync(
        string archive,
        string? password = null,
        IProgress<TurbozipProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        RunAsync(CommandLine.Test(archive, password), password, progress, null, cancellationToken);

    public async Task<IReadOnlyList<TurbozipEntry>> ListAsync(string archive, CancellationToken cancellationToken = default)
    {
        var entries = new List<TurbozipEntry>();
        await RunAsync(
            CommandLine.List(archive),
            null,
            null,
            e => entries.Add(new TurbozipEntry(
                e.Name ?? "", e.Size ?? 0, e.CompressedSize ?? 0, e.Modified ?? default, e.Encrypted ?? false)),
            cancellationToken).ConfigureAwait(false);
        return entries;
    }

    private Task<TurbozipResult> RunAsync(
        string[] args,
        string? password,
        IProgress<TurbozipProgress>? progress,
        Action<CliEvent>? onEntry,
        CancellationToken ct) =>
        CliProcess.RunAsync(
            ExecutableLocator.Find(_options.ExecutablePath, ExecutableLocator.DefaultRoots()),
            args, password, progress, onEntry, ct);
}
