using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Zipflare.Client;

/// <summary>One run of the command line: password in, events out.</summary>
internal static class CliProcess
{
    private const int ErrorTail = 2_000;

    private static readonly Encoding Utf8 = new UTF8Encoding(false);

    public static async Task<ZipflareResult> RunAsync(
        string executable,
        IReadOnlyList<string> args,
        string? password,
        IProgress<ZipflareProgress>? progress,
        Action<CliEvent>? onEntry,
        TimeSpan cancelTimeout,
        Action<string>? cleanUp,
        CancellationToken ct)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(
                executable, CommandLine.Join(args, RuntimeInformation.IsOSPlatform(OSPlatform.Windows)))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Utf8,
                StandardErrorEncoding = Utf8,
            },
            EnableRaisingEvents = true,
        };
        var exited = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        process.Exited += (_, _) => exited.TrySetResult(true);
        var runId = Temporaries.NewRunId();
        process.StartInfo.EnvironmentVariables["ZIPFLARE_RUN_ID"] = runId;
        process.Start();
        var killed = false;
        void KillNow() => killed |= Kill(process);
        try
        {
            var errors = process.StandardError.ReadToEndAsync();
            var listens = SendPassword(process, args, password);

            using var deadline = new CancellationTokenSource();
            using var expired = deadline.Token.Register(KillNow);
            // Declared last, so disposed first: once it is gone, no cancel can reach a disposed process.
            using var cancelled = ct.Register(() =>
            {
                // Asked over stdin it cleans up after itself; "list" does not listen, and writes nothing.
                if (!listens)
                {
                    KillNow();
                    return;
                }

                Send(process, "cancel\n");
                deadline.CancelAfter(cancelTimeout);
            });

            var warnings = new List<string>();
            CliEvent? error = null, done = null;
            long total = 0;
            var entry = "";
            while (await process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                if (line.Length == 0)
                    continue;

                CliEvent message;
                try
                {
                    message = Protocol.Parse(line);
                }
                // "killed" is only set once Kill returns, which may be after the reader sees what it cut.
                catch (ZipflareException) when (killed || ct.IsCancellationRequested)
                {
                    break; // A line cut in half.
                }

                switch (message.Type)
                {
                    case "start":
                        total = message.TotalBytes ?? 0;
                        progress?.Report(new ZipflareProgress(0, total, entry, 0));
                        break;
                    case "progress":
                        entry = message.Entry ?? "";
                        progress?.Report(new ZipflareProgress(
                            message.Bytes ?? 0, message.TotalBytes ?? total, entry, message.BytesPerSecond ?? 0));
                        break;
                    case "entry":
                        onEntry?.Invoke(message);
                        break;
                    case "warning":
                        warnings.Add(message.Message ?? "");
                        break;
                    case "error":
                        error = message;
                        break;
                    case "done":
                        done = message;
                        break;
                }
            }

            await exited.Task.ConfigureAwait(false);
            var exitCode = process.ExitCode;
            // Finished is finished, even if a cancel arrived too late: the result is on disk.
            var succeeded = done is not null && error is null && exitCode == 0;
            if (!succeeded && (killed || (error is null && ct.IsCancellationRequested)))
                throw new OperationCanceledException(ct);

            if (error is not null)
                throw Protocol.ToException(error.Code ?? "failure", error.Message ?? "", exitCode, ct);

            if (!succeeded)
            {
                var tail = (await errors.ConfigureAwait(false)).Trim();
                if (tail.Length > ErrorTail)
                    tail = tail.Substring(tail.Length - ErrorTail);
                throw new ZipflareException(
                    ZipflareErrorCode.Failure, $"zipflare exited with code {exitCode} without a result. {tail}", exitCode);
            }

            var elapsed = TimeSpan.FromMilliseconds(done!.ElapsedMs ?? 0);
            // The command line does not promise a last report at 100%.
            var speed = (long)(total / Math.Max(0.001, elapsed.TotalSeconds));
            progress?.Report(new ZipflareProgress(total, total, entry, speed));
            return new ZipflareResult(warnings, elapsed);
        }
        finally
        {
            // Left early, on a bad line or a throwing callback: nobody would read what it goes on writing.
            KillNow();
            if (killed)
            {
                process.WaitForExit();
                cleanUp?.Invoke(runId);
            }

            Close(process);
        }
    }

    // Process.Dispose leaves the streams the caller has touched open until they are collected.
    private static void Close(Process process)
    {
        process.StandardOutput.Dispose();
        process.StandardError.Dispose();
        try
        {
            process.StandardInput.Dispose();
        }
        catch (IOException)
        {
            // The other end is gone, and there was something left to flush.
        }
    }

    /// <summary>True when the command reads stdin; "list" has no password option and reads nothing.</summary>
    private static bool SendPassword(Process process, IReadOnlyList<string> args, string? password)
    {
        if (args[args.Count - 1] != "--password-stdin")
        {
            process.StandardInput.Close();
            return false;
        }

        Send(process, password + "\n");
        return true;
    }

    // Bytes, not the writer: its encoding is the console's. The stream stays open for "cancel".
    private static void Send(Process process, string line)
    {
        try
        {
            var bytes = Utf8.GetBytes(line);
            var input = process.StandardInput.BaseStream;
            input.Write(bytes, 0, bytes.Length);
            input.Flush();
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // It exited without reading; its output says why.
        }
    }

    private static bool Kill(Process process)
    {
        try
        {
            if (process.HasExited)
                return false;

            process.Kill();
            return true;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false; // It exited in between.
        }
    }
}
