using System;
using System.Collections.Generic;
using System.IO;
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
        var args = CommandLine.Compress(inputs, output, options);
        var full = Path.GetFullPath(output);
        return RunAsync(
            args, options.Password, progress, null,
            started => Temporaries.Delete(Path.GetDirectoryName(full)!, Path.GetFileName(full), recursive: false, started),
            cancellationToken);
    }

    public Task<TurbozipResult> ExtractAsync(
        string archive,
        string destination,
        ExtractOptions? options = null,
        IProgress<TurbozipProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new ExtractOptions();
        var args = CommandLine.Extract(archive, destination, options);
        var full = Path.GetFullPath(destination);
        return RunAsync(
            args, options.Password, progress, null,
            started => Temporaries.Delete(full, "", recursive: true, started),
            cancellationToken);
    }

    /// <summary>Reads every entry to the end, checking it, without writing anything.</summary>
    public Task<TurbozipResult> TestAsync(
        string archive,
        string? password = null,
        IProgress<TurbozipProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        RunAsync(CommandLine.Test(archive, password), password, progress, null, null, cancellationToken);

    public async Task<IReadOnlyList<TurbozipEntry>> ListAsync(string archive, CancellationToken cancellationToken = default)
    {
        var entries = new List<TurbozipEntry>();
        await RunAsync(
            CommandLine.List(archive),
            null,
            null,
            e => entries.Add(new TurbozipEntry(
                e.Name ?? "", e.Size ?? 0, e.CompressedSize ?? 0, e.Modified ?? default, e.Encrypted ?? false)),
            null,
            cancellationToken).ConfigureAwait(false);
        return entries;
    }

    private async Task<TurbozipResult> RunAsync(
        string[] args,
        string? password,
        IProgress<TurbozipProgress>? progress,
        Action<CliEvent>? onEntry,
        Action<DateTime>? cleanUp,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return await CliProcess.RunAsync(
            ExecutableLocator.Find(_options.ExecutablePath, ExecutableLocator.DefaultRoots()),
            args, password, progress, onEntry, _options.CancelTimeout, cleanUp, ct).ConfigureAwait(false);
    }
}
