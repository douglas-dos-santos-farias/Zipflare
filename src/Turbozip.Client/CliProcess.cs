using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Turbozip.Client;

/// <summary>One run of the command line: password in, events out.</summary>
internal static class CliProcess
{
    private const int ErrorTail = 2_000;

    private static readonly Encoding Utf8 = new UTF8Encoding(false);

    public static async Task<TurbozipResult> RunAsync(
        string executable,
        IReadOnlyList<string> args,
        string? password,
        IProgress<TurbozipProgress>? progress,
        Action<CliEvent>? onEntry,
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
        process.Start();
        try
        {
            var errors = process.StandardError.ReadToEndAsync();
            SendPassword(process, args, password);

            var warnings = new List<string>();
            CliEvent? error = null, done = null;
            long total = 0;
            var entry = "";
            while (await process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                if (line.Length == 0)
                    continue;

                var message = Protocol.Parse(line);
                switch (message.Type)
                {
                    case "start":
                        total = message.TotalBytes ?? 0;
                        progress?.Report(new TurbozipProgress(0, total, entry, 0));
                        break;
                    case "progress":
                        entry = message.Entry ?? "";
                        progress?.Report(new TurbozipProgress(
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
            if (error is not null)
                throw Protocol.ToException(error.Code ?? "failure", error.Message ?? "", exitCode, ct);

            if (done is null || exitCode != 0)
            {
                var tail = (await errors.ConfigureAwait(false)).Trim();
                if (tail.Length > ErrorTail)
                    tail = tail.Substring(tail.Length - ErrorTail);
                throw new TurbozipException(
                    TurbozipErrorCode.Failure, $"turbozip exited with code {exitCode} without a result. {tail}", exitCode);
            }

            var elapsed = TimeSpan.FromMilliseconds(done.ElapsedMs ?? 0);
            // The command line does not promise a last report at 100%.
            var speed = (long)(total / Math.Max(0.001, elapsed.TotalSeconds));
            progress?.Report(new TurbozipProgress(total, total, entry, speed));
            return new TurbozipResult(warnings, elapsed);
        }
        finally
        {
            // Left early, on a bad line or a throwing callback: nobody would read what it goes on writing.
            Kill(process);
        }
    }

    private static void SendPassword(Process process, IReadOnlyList<string> args, string? password)
    {
        try
        {
            // "list" has no password option and reads nothing.
            if (args[args.Count - 1] != "--password-stdin")
            {
                process.StandardInput.Close();
                return;
            }

            // Bytes, not the writer: its encoding is the console's. The stream stays open for "cancel".
            var line = Utf8.GetBytes(password + "\n");
            var input = process.StandardInput.BaseStream;
            input.Write(line, 0, line.Length);
            input.Flush();
        }
        catch (IOException)
        {
            // It exited without reading; its output says why.
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill();
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // It exited in between.
        }
    }
}
