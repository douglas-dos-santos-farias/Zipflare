using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Zipflare.Client;

/// <summary>Runs the zipflare command line, one process per call. Safe to share between threads.</summary>
public sealed class ZipflareClient(ZipflareClientOptions? options = null)
{
    private readonly ZipflareClientOptions _options = options ?? new ZipflareClientOptions();

    public Task<ZipflareResult> CompressAsync(
        IEnumerable<string> inputs,
        string output,
        CompressOptions? options = null,
        IProgress<ZipflareProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new CompressOptions();
        var args = CommandLine.Compress(inputs, output, options);
        var full = Path.GetFullPath(output);
        return RunAsync(
            args, options.Password, progress, null,
            runId => Temporaries.Delete(Path.GetDirectoryName(full)!, runId, recursive: false),
            cancellationToken);
    }

    public Task<ZipflareResult> ExtractAsync(
        string archive,
        string destination,
        ExtractOptions? options = null,
        IProgress<ZipflareProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new ExtractOptions();
        var args = CommandLine.Extract(archive, destination, options);
        var full = Path.GetFullPath(destination);
        return RunAsync(
            args, options.Password, progress, null,
            runId => Temporaries.Delete(full, runId, recursive: true),
            cancellationToken);
    }

    /// <summary>Reads every entry to the end, checking it, without writing anything.</summary>
    public Task<ZipflareResult> TestAsync(
        string archive,
        string? password = null,
        IProgress<ZipflareProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        RunAsync(CommandLine.Test(archive, password), password, progress, null, null, cancellationToken);

    public async Task<IReadOnlyList<ZipflareEntry>> ListAsync(string archive, CancellationToken cancellationToken = default)
    {
        var entries = new List<ZipflareEntry>();
        await RunAsync(
            CommandLine.List(archive),
            null,
            null,
            e => entries.Add(new ZipflareEntry(
                e.Name ?? "", e.Size ?? 0, e.CompressedSize ?? 0, e.Modified ?? default, e.Encrypted ?? false)),
            null,
            cancellationToken).ConfigureAwait(false);
        return entries;
    }

    private async Task<ZipflareResult> RunAsync(
        string[] args,
        string? password,
        IProgress<ZipflareProgress>? progress,
        Action<CliEvent>? onEntry,
        Action<string>? cleanUp,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return await CliProcess.RunAsync(
            ExecutableLocator.Find(_options.ExecutablePath, ExecutableLocator.DefaultRoots()),
            args, password, progress, onEntry, _options.CancelTimeout, cleanUp, ct).ConfigureAwait(false);
    }
}
