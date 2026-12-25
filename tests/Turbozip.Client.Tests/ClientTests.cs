namespace Turbozip.Client.Tests;

/// <summary>Against the real command line: the published one named by TURBOZIP_EXE, else the one built with the tests.</summary>
[Collection("turbozip processes")]
public sealed class ClientTests : IDisposable
{
    private const string Password = "s3cr3t Pass!";

    internal static readonly string Executable = Environment.GetEnvironmentVariable("TURBOZIP_EXE") is { Length: > 0 } exe
        ? exe
        : Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "turbozip.exe" : "turbozip");

    private readonly TempDir _temp = new();
    private readonly byte[] _big = new byte[500_000];
    private readonly TurbozipClient _client = new(new() { ExecutablePath = Executable });

    public ClientTests() => new Random(7).NextBytes(_big);

    public void Dispose() => _temp.Dispose();

    private string Tree()
    {
        var tree = Directory.CreateDirectory(_temp.At("tree")).FullName;
        File.WriteAllBytes(Path.Combine(tree, "big.bin"), _big);
        File.WriteAllText(Path.Combine(tree, "ação.txt"), "small");
        return tree;
    }

    private sealed class Recorder : IProgress<TurbozipProgress>
    {
        public List<TurbozipProgress> Reports { get; } = [];

        public void Report(TurbozipProgress value) => Reports.Add(value);
    }

    [Fact]
    public async Task RoundTrip()
    {
        var progress = new Recorder();

        var result = await _client.CompressAsync([Tree()], _temp.At("x.zip"), new() { BlockSize = 65536 }, progress);
        var entries = await _client.ListAsync(_temp.At("x.zip"));
        await _client.TestAsync(_temp.At("x.zip"));
        await _client.ExtractAsync(_temp.At("x.zip"), _temp.At("out"));

        Assert.Empty(result.Warnings);
        Assert.True(result.Elapsed >= TimeSpan.Zero);
        Assert.Equal((0L, _big.Length + 5L), (progress.Reports[0].ProcessedBytes, progress.Reports[0].TotalBytes));
        Assert.Equal(progress.Reports[^1].TotalBytes, progress.Reports[^1].ProcessedBytes);
        var big = Assert.Single(entries, e => e.Name == "tree/big.bin");
        Assert.Equal((_big.Length, false, false), (big.Size, big.IsEncrypted, big.IsDirectory));
        Assert.True(big.CompressedSize > 0);
        Assert.Contains(entries, e => e.Name == "tree/ação.txt");
        Assert.Equal(_big, File.ReadAllBytes(_temp.At("out", "tree", "big.bin")));
        Assert.Equal("small", File.ReadAllText(_temp.At("out", "tree", "ação.txt")));
    }

    [Fact]
    public async Task Password_RoundTrips_AndAWrongOneThrows()
    {
        await _client.CompressAsync([Tree()], _temp.At("x.zip"), new() { Password = Password });

        await _client.TestAsync(_temp.At("x.zip"), Password);
        await _client.ExtractAsync(_temp.At("x.zip"), _temp.At("out"), new() { Password = Password });
        var error = await Assert.ThrowsAsync<WrongPasswordException>(() => _client.TestAsync(_temp.At("x.zip"), "not it"));

        Assert.Equal(3, error.ExitCode);
        Assert.Equal(_big, File.ReadAllBytes(_temp.At("out", "tree", "big.bin")));
        Assert.All((await _client.ListAsync(_temp.At("x.zip"))).Where(e => !e.IsDirectory), e => Assert.True(e.IsEncrypted));
    }

    [Fact]
    public async Task ExistingOutput_Throws_AndSkipWarns()
    {
        var tree = Tree();
        await _client.CompressAsync([tree], _temp.At("x.zip"));

        await Assert.ThrowsAsync<DestinationExistsException>(() => _client.CompressAsync([tree], _temp.At("x.zip")));
        var skipped = await _client.CompressAsync([tree], _temp.At("x.zip"), new() { ExistingFiles = ExistingFiles.Skip });

        Assert.NotEmpty(skipped.Warnings);
    }

    [Fact]
    public async Task NotAnArchive_Throws_CorruptArchive()
    {
        File.WriteAllBytes(_temp.At("bad.zip"), _big[..1000]);

        await Assert.ThrowsAsync<CorruptArchiveException>(() => _client.ListAsync(_temp.At("bad.zip")));
    }

    [Fact]
    public async Task OddNames_ReachTheCli()
    {
        var folder = Directory.CreateDirectory(_temp.At("com espaço")).FullName;
        File.WriteAllText(Path.Combine(folder, "-n.txt"), "dash");
        const string output = "-x y.zip";
        try
        {
            await _client.CompressAsync([Path.Combine(folder, "-n.txt")], output, new() { ExistingFiles = ExistingFiles.Overwrite });
            await _client.ExtractAsync(output, folder + Path.DirectorySeparatorChar + "out" + Path.DirectorySeparatorChar,
                new() { Include = ["-n.txt"] });

            Assert.Equal("dash", File.ReadAllText(Path.Combine(folder, "out", "-n.txt")));
        }
        finally
        {
            File.Delete(output);
        }
    }

    [Fact]
    public async Task MissingExecutable_Throws_FileNotFound()
    {
        var client = new TurbozipClient(new() { ExecutablePath = _temp.At("nowhere") });

        var error = await Assert.ThrowsAsync<FileNotFoundException>(() => client.ListAsync("x.zip"));

        Assert.Contains("nowhere", error.Message);
    }

    [Fact]
    public async Task ProcessWithoutProtocol_Throws_TurbozipException()
    {
        var name = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
        var dotnet = Environment.GetEnvironmentVariable("PATH")!.Split(Path.PathSeparator)
            .Select(directory => Path.Combine(directory, name)).First(File.Exists);
        var client = new TurbozipClient(new() { ExecutablePath = dotnet });

        var error = await Assert.ThrowsAsync<TurbozipException>(() => client.CompressAsync(["a"], _temp.At("x.zip")));

        Assert.Equal(TurbozipErrorCode.Failure, error.Code);
    }

    // Process.Dispose leaves the pipes the caller has touched to the garbage collector.
    [Fact]
    public async Task Runs_DoNotAccumulateHandles()
    {
        await _client.CompressAsync([Tree()], _temp.At("x.zip"));
        await _client.TestAsync(_temp.At("x.zip"));
        GC.Collect();
        GC.WaitForPendingFinalizers();
        var before = Handles();

        for (var i = 0; i < 40; i++)
            await _client.TestAsync(_temp.At("x.zip"));

        Assert.InRange(Handles() - before, int.MinValue, 60);

        static int Handles()
        {
            using var current = System.Diagnostics.Process.GetCurrentProcess();
            return OperatingSystem.IsWindows() ? current.HandleCount : Directory.GetFileSystemEntries("/proc/self/fd").Length;
        }
    }

    [Theory]
    [InlineData(-2000.0)]
    [InlineData(double.MaxValue)]
    public void CancelTimeout_OutOfRange_IsRefusedWhereItIsSet(double milliseconds)
    {
        var timeout = milliseconds == double.MaxValue ? TimeSpan.MaxValue : TimeSpan.FromMilliseconds(milliseconds);

        Assert.Throws<ArgumentOutOfRangeException>(() => new TurbozipClientOptions { CancelTimeout = timeout });
    }

    [Fact]
    public void CancelTimeout_AcceptsZeroAndInfinite()
    {
        Assert.Equal(TimeSpan.Zero, new TurbozipClientOptions { CancelTimeout = TimeSpan.Zero }.CancelTimeout);
        Assert.Equal(
            Timeout.InfiniteTimeSpan,
            new TurbozipClientOptions { CancelTimeout = Timeout.InfiniteTimeSpan }.CancelTimeout);
    }

    private sealed class CountingContext : SynchronizationContext
    {
        public int Posts;

        public override void Post(SendOrPostCallback d, object? state)
        {
            Interlocked.Increment(ref Posts);
            base.Post(d, state);
        }
    }

    [Fact]
    public async Task DoesNotPostToCallerContext()
    {
        await _client.CompressAsync([Tree()], _temp.At("x.zip"));
        var context = new CountingContext();

        await Task.Run(() =>
        {
            SynchronizationContext.SetSynchronizationContext(context);
            try
            {
                _client.ListAsync(_temp.At("x.zip")).GetAwaiter().GetResult();
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(null);
            }
        }).WaitAsync(TimeSpan.FromMinutes(1));

        Assert.Equal(0, context.Posts);
    }

    private static string Rid => OperatingSystem.IsWindows() ? "win-x64" : "linux-x64";

    private static string Name => OperatingSystem.IsWindows() ? "turbozip.exe" : "turbozip";

    private string Put(params string[] folders)
    {
        var folder = Directory.CreateDirectory(_temp.At(folders)).FullName;
        var path = Path.Combine(folder, Name);
        File.WriteAllText(path, "");
        return path;
    }

    [Fact]
    public void Find_PrefersTheExplicitPath_ThenTheFirstRootThatHasIt()
    {
        var chosen = Put("chosen");
        var second = Put("second", "turbozip", Rid);
        Put("third", "turbozip", Rid);
        string[] roots = [_temp.At("first"), _temp.At("second"), _temp.At("third")];

        Assert.Equal(chosen, ExecutableLocator.Find(chosen, roots));
        Assert.Equal(second, ExecutableLocator.Find(null, roots));
    }

    [Fact]
    public void Find_SaysEveryPlaceItLooked()
    {
        var error = Assert.Throws<FileNotFoundException>(
            () => ExecutableLocator.Find(null, [_temp.At("first"), _temp.At("second")]));

        Assert.Contains(_temp.At("first", "turbozip", Rid, Name), error.Message);
        Assert.Contains(_temp.At("second", "turbozip", Rid, Name), error.Message);
    }

    [Fact]
    public void DefaultRoots_IncludeTheApplication_AndItsBin()
    {
        var roots = ExecutableLocator.DefaultRoots().ToList();

        Assert.Equal(AppContext.BaseDirectory, roots[0]);
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "bin"), roots[1]);
    }

    // A non-root process cannot chmod a file of another user: say what to do instead of "Permission denied".
    [Fact]
    public void EnsureExecutable_SaysHowToFixWhatItCannot()
    {
        var error = Assert.Throws<UnauthorizedAccessException>(
            () => ExecutableLocator.EnsureExecutable("/app/turbozip", _ => false, _ => false));

        Assert.Contains("chmod +x '/app/turbozip'", error.Message);
        ExecutableLocator.EnsureExecutable("/app/turbozip", _ => false, _ => true); // already executable
        ExecutableLocator.EnsureExecutable("/app/turbozip", _ => true, _ => false); // fixed by us
    }

    // Restoring a package loses the execute bit.
    [Fact]
    public void Find_MakesThePackagedFileExecutable()
    {
        if (OperatingSystem.IsWindows())
            return;

        var path = Put("package", "turbozip", Rid);
        File.WriteAllText(path, "#!/bin/sh\nexit 0\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        ExecutableLocator.Find(null, [_temp.At("package")]);

        Assert.True(File.GetUnixFileMode(path).HasFlag(UnixFileMode.UserExecute));
    }
}
