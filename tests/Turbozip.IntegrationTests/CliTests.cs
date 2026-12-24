using System.Diagnostics;
using System.Text.Json;

namespace Turbozip.IntegrationTests;

public sealed class CliTests : IDisposable
{
    private const string Password = "s3cr3t Pass!";

    private readonly TempDir _temp = new();
    private readonly byte[] _big = new byte[500_000];

    public CliTests() => new Random(7).NextBytes(_big);

    private string At(params string[] names) => Path.Combine([_temp.Path, .. names]);

    private string Tree()
    {
        var tree = Directory.CreateDirectory(At("tree")).FullName;
        File.WriteAllBytes(Path.Combine(tree, "big.bin"), _big);
        File.WriteAllText(Path.Combine(tree, "ação.txt"), "small");
        return tree;
    }

    private static string Type(JsonElement e) => e.GetProperty("type").GetString()!;

    /// <summary>Every line has the version; a success is start, anything but errors, done. Warnings may come first.</summary>
    private static List<JsonElement> Succeeded(CliResult result)
    {
        Assert.True(result.ExitCode == 0, result.Output + result.Error);
        var events = result.Events;
        Assert.All(events, e => Assert.Equal(1, e.GetProperty("v").GetInt32()));
        var types = events.Select(Type).SkipWhile(t => t == "warning").ToList();
        Assert.Equal("start", types[0]);
        Assert.Equal("done", types[^1]);
        Assert.All(types[1..^1], t => Assert.Contains(t, new[] { "progress", "entry", "warning" }));
        Assert.True(events[^1].GetProperty("elapsedMs").GetInt64() >= 0);
        return events;
    }

    private static void Failed(CliResult result, int exitCode, string code)
    {
        Assert.True(result.ExitCode == exitCode, $"{result.ExitCode}: {result.Output}{result.Error}");
        var last = result.Events[^1];
        Assert.Equal("error", Type(last));
        Assert.Equal(code, last.GetProperty("code").GetString());
        Assert.NotEmpty(last.GetProperty("message").GetString()!);
        Assert.DoesNotContain("done", result.Events.Select(Type));
        Assert.DoesNotContain("   at ", result.Output + result.Error);
    }

    [Fact]
    public void RoundTrip_CompressListTestExtract()
    {
        var events = Succeeded(Cli.Run(null, "compress", Tree(), "-o", At("x.zip"), "--block-size", "64k", "--level", "1", "--threads", "2", "--json"));
        var total = events.First(e => Type(e) == "start").GetProperty("totalBytes").GetInt64();
        Assert.Equal(_big.Length + 5, total);
        var progress = events.First(e => Type(e) == "progress");
        Assert.Equal(total, progress.GetProperty("totalBytes").GetInt64());
        Assert.InRange(progress.GetProperty("bytes").GetInt64(), 0, total);
        Assert.True(progress.GetProperty("bytesPerSecond").GetInt64() >= 0);
        Assert.StartsWith("tree", progress.GetProperty("entry").GetString());

        var listed = Succeeded(Cli.Run(null, "list", At("x.zip"), "--json"));
        var entry = listed.Single(e => Type(e) == "entry" && e.GetProperty("name").GetString() == "tree/big.bin");
        Assert.Equal(_big.Length, entry.GetProperty("size").GetInt64());
        Assert.True(entry.GetProperty("compressedSize").GetInt64() > 0);
        Assert.True(entry.GetProperty("modified").TryGetDateTimeOffset(out _));
        Assert.False(entry.GetProperty("encrypted").GetBoolean());

        Succeeded(Cli.Run(null, "test", At("x.zip"), "--json"));
        Succeeded(Cli.Run(null, "extract", At("x.zip"), "-d", At("out"), "--threads", "2", "--json"));
        Assert.Equal(_big, File.ReadAllBytes(At("out", "tree", "big.bin")));
        Assert.Equal("small", File.ReadAllText(At("out", "tree", "ação.txt")));
    }

    [Fact]
    public void Volumes_Include_AndExistingFiles()
    {
        var tree = Tree();
        Succeeded(Cli.Run(null, "compress", tree, "-o", At("x.zip"), "--volume-size", "64k", "--json"));
        Assert.True(File.Exists(At("x.zip.002")));
        Failed(Cli.Run(null, "compress", tree, "-o", At("x.zip"), "--volume-size", "64k", "--json"), 1, "destinationExists");
        var skipped = Succeeded(Cli.Run(null, "compress", tree, "-o", At("x.zip"), "--volume-size", "64k", "--skip-existing", "--json"));
        Assert.Contains("warning", skipped.Select(Type));
        Succeeded(Cli.Run(null, "compress", tree, "-o", At("x.zip"), "--volume-size", "64k", "--overwrite", "--json"));

        Succeeded(Cli.Run(null, "extract", At("x.zip.001"), "-d", At("out"), "--include", "tree/ação.txt", "--json"));
        Assert.Equal([At("out", "tree", "ação.txt")], Directory.GetFiles(At("out"), "*", SearchOption.AllDirectories));
        Failed(Cli.Run(null, "extract", At("x.zip.001"), "-d", At("out"), "--include", "tree/ação.txt", "--json"), 1, "destinationExists");
        Succeeded(Cli.Run(null, "extract", At("x.zip.001"), "-d", At("out"), "--skip-existing", "--json"));
        Succeeded(Cli.Run(null, "extract", At("x.zip.001"), "-d", At("out"), "--overwrite", "--json"));
    }

    [Fact]
    public void Password_ComesFromStdin_AndIsNeverShown()
    {
        var runs = new List<CliResult>();
        CliResult Run(string? stdin, params string[] args)
        {
            runs.Add(Cli.Run(stdin, args));
            return runs[^1];
        }

        Succeeded(Run(Password + "\n", "compress", Tree(), "-o", At("x.zip"), "--encrypt", "--password-stdin", "--json"));
        var listed = Succeeded(Run(null, "list", At("x.zip"), "--json"));
        Assert.All(listed.Where(e => Type(e) == "entry" && !e.GetProperty("name").GetString()!.EndsWith('/')),
            e => Assert.True(e.GetProperty("encrypted").GetBoolean()));
        Succeeded(Run(Password + "\n", "test", At("x.zip"), "--password-stdin", "--json"));
        Succeeded(Run(Password + "\n", "extract", At("x.zip"), "-d", At("out"), "--password-stdin", "--json"));
        Assert.Equal(_big, File.ReadAllBytes(At("out", "tree", "big.bin")));

        Failed(Run("not it\n", "test", At("x.zip"), "--password-stdin", "--json"), 3, "wrongPassword");
        Failed(Run("\n", "test", At("x.zip"), "--password-stdin", "--json"), 3, "wrongPassword");
        Failed(Run(null, "extract", At("x.zip"), "-d", At("none"), "--json"), 3, "wrongPassword");
        Assert.False(Directory.Exists(At("none")));

        Assert.All(runs, r => Assert.DoesNotContain(Password, r.Output + r.Error));
    }

    // .NET Framework may put a byte order mark before whatever is written to a child's stdin.
    [Fact]
    public void PasswordStdin_AcceptsUtf8Bom()
    {
        Succeeded(Cli.Run(Password + "\n", "compress", Tree(), "-o", At("x.zip"), "--encrypt", "--password-stdin", "--json"));

        Succeeded(Cli.Run("\uFEFF" + Password + "\n", "test", At("x.zip"), "--password-stdin", "--json"));
    }

    // With Console.InputEncoding set to UTF-16, .NET Framework writes its mark and then our UTF-8 bytes.
    [Fact]
    public async Task PasswordStdin_IgnoresAnyByteOrderMark()
    {
        Succeeded(Cli.Run(Password + "\n", "compress", Tree(), "-o", At("x.zip"), "--encrypt", "--password-stdin", "--json"));

        using var process = Cli.Start("test", At("x.zip"), "--password-stdin", "--json");
        var output = process.StandardOutput.ReadToEndAsync();
        await process.StandardInput.BaseStream.WriteAsync((byte[])[0xFF, 0xFE, .. System.Text.Encoding.UTF8.GetBytes(Password + "\n")]);
        process.StandardInput.Close();
        var text = await output;
        Cli.Wait(process);

        Succeeded(new CliResult(process.ExitCode, text, ""));
    }

    [Theory]
    [InlineData("", "--encrypt")] // no password
    [InlineData("", "--encrypt --password-stdin")] // end of input
    [InlineData("\n", "--encrypt --password-stdin")]
    [InlineData("senhá-s3cr3t\n", "--encrypt --password-stdin")]
    [InlineData("s3cr3t\n", "--password-stdin")] // would be archived in the clear
    public void PasswordMisuse_IsUsage(string stdin, string options)
    {
        var result = Cli.Run(stdin, ["compress", Tree(), "-o", At("x.zip"), "--json", .. options.Split(' ')]);

        Failed(result, 2, "usage");
        Assert.DoesNotContain("s3cr3t", result.Output + result.Error);
        Assert.Empty(Directory.GetFiles(_temp.Path));
    }

    [Theory]
    [InlineData("--password", "s3cr3t")]
    [InlineData("--password=s3cr3t")]
    [InlineData("--password-stdin:s3cr3t")]
    [InlineData("--pwd", "s3cr3t")]
    [InlineData("-ps3cr3t")]
    [InlineData("-p", "s3cr3t")]
    [InlineData("-P", "s3cr3t")]
    [InlineData("-Ps3cr3t")]
    [InlineData("--senha", "s3cr3t")]
    [InlineData("--json=s3cr3t")]
    public void NoOption_TakesThePassword(params string[] attempt)
    {
        foreach (var command in new[]
        {
            new[] { "compress", Tree(), "-o", At("x.zip"), "--encrypt" },
            ["extract", At("x.zip"), "-d", At("out")],
            ["test", At("x.zip")],
            ["list", At("x.zip")],
        })
        {
            var result = Cli.Run(null, [.. command, .. attempt, "--json"]);

            Failed(result, 2, "usage");
            Assert.DoesNotContain("s3cr3t", result.Output + result.Error);
        }

        Assert.Empty(Directory.GetFiles(_temp.Path));
    }

    // On compress a bare word is one more input, and naming the input that is missing is the point of that error.
    [Theory]
    [InlineData("extract x.zip -d out s3cr3t")]
    [InlineData("test x.zip s3cr3t")]
    [InlineData("list x.zip s3cr3t")]
    [InlineData("compress a -o x.zip --level s3cr3t")]
    [InlineData("compress a -o x.zip --threads=s3cr3t")]
    [InlineData("extract x.zip -d out --overwrite=s3cr3t")]
    [InlineData("extract x.zip -d out --include -Ps3cr3t")]
    [InlineData("compress a -o x.zip --senha=s3cr3t")]
    [InlineData("compress a -o x.zip -senha:s3cr3t")]
    [InlineData("compress a -o x.zip --block-size s3cr3t")]
    [InlineData("compress a -o x.zip --volume-size s3cr3t")]
    [InlineData("test --senha=s3cr3t")]
    [InlineData("list --senha=s3cr3t")]
    [InlineData("extract --senha=s3cr3t -d out")]
    [InlineData("extract x.zip -d out --include --senha=s3cr3t")]
    [InlineData("extract x.zip -d out --include a --senha=s3cr3t")]
    public void StrayWord_IsNeverQuoted(string line)
    {
        var result = Cli.Run(null, [.. line.Split(' '), "--json"]);

        Failed(result, 2, "usage");
        Assert.DoesNotContain("s3cr3t", result.Output + result.Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("frobnicate")]
    [InlineData("compress")]
    [InlineData("compress a.txt")]
    [InlineData("compress a.txt -o x.zip --level 10")]
    [InlineData("compress a.txt -o x.zip --level abc")]
    [InlineData("compress a.txt -o x.zip --threads 0")]
    [InlineData("compress a.txt -o x.zip --threads 2000000000")]
    [InlineData("extract x.zip -d out --threads 2000000000")]
    [InlineData("compress a.txt -o x.zip --block-size 1k")]
    [InlineData("compress a.txt -o x.zip --block-size 100g")]
    [InlineData("compress a.txt -o x.zip --volume-size lots")]
    [InlineData("compress a.txt -o x.zip --volume-size 9999999999999g")]
    [InlineData("compress a.txt -o x.zip --overwrite --skip-existing")]
    [InlineData("extract x.zip")]
    [InlineData("list x.zip extra")]
    public void BadCommandLine_IsUsage(string line) =>
        Failed(Cli.Run(null, [.. line.Split(' ', StringSplitOptions.RemoveEmptyEntries), "--json"]), 2, "usage");

    [Fact]
    public void Failures_HaveTheirExitCodes()
    {
        Failed(Cli.Run(null, "compress", At("absent"), "-o", At("x.zip"), "--json"), 1, "failure");
        Failed(Cli.Run(null, "list", At("absent.zip"), "--json"), 1, "failure");
        Failed(Cli.Run(null, "list", _temp.File("bad.zip", _big[..1000]), "--json"), 4, "corruptArchive");
    }

    [Theory]
    [InlineData("--json")]
    [InlineData(null)]
    public void UnexpectedError_Exits1_WithoutAStackTrace(string? json)
    {
        // An empty path is an ArgumentException, which nothing below the command line expects.
        var result = Cli.Run(null, json is null ? ["list", ""] : ["list", "", json]);

        if (json is not null)
        {
            Failed(result, 1, "failure");
            Assert.Empty(result.Error);
        }
        else
        {
            Assert.Equal(1, result.ExitCode);
            Assert.StartsWith("error: ", result.Error);
            Assert.Empty(result.Output);
        }

        Assert.DoesNotContain("   at ", result.Output + result.Error);
    }

    [Fact]
    public void WithoutJson_ProgressGoesToStderr()
    {
        var result = Cli.Run(null, "compress", Tree(), "-o", At("x.zip"), "--block-size", "64k");

        Assert.True(result.ExitCode == 0, result.Output + result.Error);
        Assert.Empty(result.Output);
        Assert.Contains("100%", result.Error.TrimEnd().Split('\r')[^1]);

        var list = Cli.Run(null, "list", At("x.zip"));
        Assert.Contains("tree/big.bin", list.Output);
    }

    [Fact]
    public void Help_WithJson_KeepsStdoutClean()
    {
        var result = Cli.Run(null, "compress", "--help", "--json");

        Assert.Equal(0, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Contains("--volume-size", result.Error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelLine_Exits5_AndLeavesNoFiles(bool volumes)
    {
        var (process, rest) = await StartLongCompression(volumes ? ["--volume-size", "64k"] : []);
        using (process)
        {
            // Stdin stays open: the reader waiting on it must not keep the process alive.
            await process.StandardInput.WriteLineAsync("cancel");
            await process.StandardInput.FlushAsync();

            await AssertCancelled(process, rest);
        }
    }

    [Theory]
    [InlineData("-INT")]
    [InlineData("-HUP")]
    [InlineData("-QUIT")]
    [InlineData("-TERM")]
    public async Task Signal_Exits5_AndLeavesNoFiles(string signal)
    {
        // Only Unix lets a test interrupt a single child process.
        if (OperatingSystem.IsWindows())
            return;

        var (process, rest) = await StartLongCompression([]);
        using (process)
        {
            using var kill = Process.Start("kill", [signal, process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)]);

            await AssertCancelled(process, rest);
        }
    }

    /// <summary>Returns once the compression has started, with the rest of its output being collected.</summary>
    private async Task<(Process, Task<string>)> StartLongCompression(string[] options)
    {
        using (var file = File.Create(At("zeros.bin")))
            file.SetLength(1L << 30);

        var process = Cli.Start(
            ["compress", At("zeros.bin"), "-o", At("x.zip"), "--threads", "1", "--level", "9", "--password-stdin", "--json", .. options]);
        await process.StandardInput.WriteLineAsync("");
        await process.StandardInput.FlushAsync();
        Assert.Contains("\"start\"", await process.StandardOutput.ReadLineAsync());
        return (process, process.StandardOutput.ReadToEndAsync());
    }

    private async Task AssertCancelled(Process process, Task<string> rest)
    {
        var output = await rest;
        Cli.Wait(process);
        Failed(new CliResult(process.ExitCode, output, ""), 5, "cancelled");
        Assert.Equal([At("zeros.bin")], Directory.GetFiles(_temp.Path));
    }

    public void Dispose() => _temp.Dispose();
}
