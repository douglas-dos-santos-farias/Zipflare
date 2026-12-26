using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Zipflare.IntegrationTests;

/// <summary>The command line as a process: the published one named by ZIPFLARE_EXE, else the one built with the tests.</summary>
internal static class Cli
{
    public static Process Start(params string[] args)
    {
        var published = Environment.GetEnvironmentVariable("ZIPFLARE_EXE") is { Length: > 0 } exe ? exe : null;
        var start = new ProcessStartInfo(
            published ?? "dotnet",
            published is null ? [Path.Combine(AppContext.BaseDirectory, "zipflare.dll"), .. args] : args)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        return Process.Start(start)!;
    }

    public static CliResult Run(string? stdin, params string[] args)
    {
        using var process = Start(args);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        try
        {
            process.StandardInput.Write(stdin);
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // It exited without reading.
        }

        Wait(process);
        return new CliResult(process.ExitCode, output.Result, error.Result);
    }

    public static void Wait(Process process)
    {
        if (!process.WaitForExit(TimeSpan.FromMinutes(20)))
        {
            process.Kill();
            throw new TimeoutException("zipflare did not exit.");
        }
    }

    public static List<JsonElement> Events(string output) =>
        [.. output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonDocument.Parse(line).RootElement)];
}

internal sealed record CliResult(int ExitCode, string Output, string Error)
{
    public List<JsonElement> Events => Cli.Events(Output);
}
