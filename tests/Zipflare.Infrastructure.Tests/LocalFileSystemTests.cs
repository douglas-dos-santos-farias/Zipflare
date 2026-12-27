using System.Diagnostics;
using Zipflare.Domain;
using Zipflare.Infrastructure.FileSystem;

namespace Zipflare.Infrastructure.Tests;

public sealed class LocalFileSystemTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("zipflare-fs-").FullName;
    private readonly LocalFileSystem _fs = new();
    private readonly List<string> _warnings = [];

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string At(string relative) => Path.Combine(_root, relative);

    private string Write(string relative, string content = "x")
    {
        var path = At(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private string[] Names(params string[] inputs) =>
        [.. _fs.Scan(inputs, At("out.zip"), _warnings.Add).Select(f => f.Entry.Name)];

    private string[] Files() => [.. Directory.GetFileSystemEntries(_root).Select(p => Path.GetFileName(p)).Order(StringComparer.Ordinal)];

    private async Task Save(string path, OverwritePolicy policy, string content)
    {
        await using var output = _fs.CreateOutput(path, policy)!;
        output.Stream.Write(System.Text.Encoding.UTF8.GetBytes(content));
        output.Commit(null, null);
    }

    [Fact]
    public void Scan_NamesAreRelativeWithSlashes()
    {
        var single = Write("single.txt", "abc");
        Write("dir/a.txt");
        Write("dir/sub/b.txt");
        Directory.CreateDirectory(At("dir/empty"));

        var found = _fs.Scan([single, At("dir") + Path.DirectorySeparatorChar], At("out.zip"), _warnings.Add);

        Assert.Equal(
            ["single.txt", "dir", "dir/a.txt", "dir/empty", "dir/sub", "dir/sub/b.txt"],
            found.Select(f => f.Entry.Name));
        Assert.Equal(3, found[0].Entry.Size);
        Assert.Equal(single, found[0].FullPath);
        Assert.True(found[3].Entry.IsDirectory);
        Assert.Equal(0, found[3].Entry.Size);
        Assert.Empty(_warnings);
    }

    [Fact]
    public void Scan_IncludesHiddenFiles()
    {
        var hidden = Write("dir/.hidden");
        if (OperatingSystem.IsWindows())
            File.SetAttributes(hidden, FileAttributes.Hidden | FileAttributes.System);

        Assert.Equal(["dir", "dir/.hidden"], Names(At("dir")));
        File.SetAttributes(hidden, FileAttributes.Normal);
    }

    [Fact]
    public void Scan_ExcludesOutputItsVolumesAndTemporaries()
    {
        var guid = Guid.NewGuid().ToString("N");
        string[] excluded = ["out.zip", "out.zip.001", "out.zip.1000", $"out.zip.{guid}.tmp", $"out.zip.002.{guid}.tmp"];
        string[] kept = ["out.zip.01", "out.zip.bak", "out.zip.tmp", "out.zip2", "xout.zip"];
        foreach (var name in excluded.Concat(kept))
            Write(name);

        Assert.Equal(
            kept.Select(n => $"{Path.GetFileName(_root)}/{n}").Order(StringComparer.Ordinal),
            Names(_root).Skip(1));
        Assert.Equal(2, _warnings.Count);
        Assert.Contains(_warnings, w => w.Contains("out.zip.001"));
        Assert.Contains(_warnings, w => w.Contains("out.zip.1000"));
    }

    [Theory]
    [InlineData("a.zip")]
    [InlineData("a.zip.001")]
    public void Scan_InputThatIsTheOutput_Throws(string input)
    {
        Write(input, "only copy");
        var other = Write("other.txt");

        var error = Assert.Throws<ZipflareException>(() => _fs.Scan([other, At(input)], At("a.zip"), _warnings.Add));

        Assert.Equal(ErrorCode.Usage, error.Code);
    }

    [Fact]
    public void Scan_FolderMatchingTheVolumePattern_IsIncluded()
    {
        Write("fotos.2024/a.jpg");

        var found = _fs.Scan([At("fotos.2024")], At("fotos"), _warnings.Add);

        Assert.Equal(["fotos.2024", "fotos.2024/a.jpg"], found.Select(f => f.Entry.Name));
        Assert.Empty(_warnings);
    }

    [Fact]
    public void Scan_ReportsCurrentSizeOfFileBeingWritten()
    {
        Directory.CreateDirectory(At("dir"));
        using var writer = new FileStream(At("dir/log"), FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite);
        writer.Write(new byte[1_000_000]);
        writer.Flush();

        var found = _fs.Scan([At("dir")], At("out.zip"), _warnings.Add);

        Assert.Equal(1_000_000, found[1].Entry.Size);
    }

    [Fact]
    public void Scan_SpecialFiles_AreSkippedWithWarning()
    {
        if (!OperatingSystem.IsLinux())
            return;

        Directory.CreateDirectory(At("dir"));
        using (var process = Process.Start("mkfifo", [At("dir/pipe")]))
        {
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
        }

        Assert.Equal(["dir"], Names(At("dir"), At("dir/pipe"), "/dev/zero"));
        Assert.Equal(3, _warnings.Count);
    }

    [Fact]
    public void Scan_MissingInput_Throws()
    {
        var error = Assert.Throws<ZipflareException>(() => Names(At("nope")));

        Assert.Equal(ErrorCode.Failure, error.Code);
    }

    [Fact]
    public void Scan_DirectoryLink_IsSkippedWithWarning()
    {
        Write("outside/secret.txt");
        Directory.CreateDirectory(At("dir"));
        LinkDirectory(At("dir/out"), At("outside"));
        LinkDirectory(At("dir/loop"), At("dir"));

        Assert.Equal(["dir"], Names(At("dir")));
        Assert.Equal(2, _warnings.Count);
        Assert.Empty(Names(At("dir/out")));
        Assert.Equal(3, _warnings.Count);

        // Remove the links before the recursive cleanup.
        Directory.Delete(At("dir/out"));
        Directory.Delete(At("dir/loop"));
    }

    [Fact]
    public void Scan_FileLink_IsSkippedWithWarning()
    {
        var target = Write("target.txt");
        Directory.CreateDirectory(At("dir"));
        try
        {
            File.CreateSymbolicLink(At("dir/link"), target);
        }
        catch (IOException) when (OperatingSystem.IsWindows())
        {
            return; // No privilege to create symbolic links.
        }

        Assert.Equal(["dir"], Names(At("dir")));
        Assert.Contains("link", Assert.Single(_warnings));
    }

    // Junctions need no privilege on Windows.
    private static void LinkDirectory(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        using var process = Process.Start(new ProcessStartInfo("cmd", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            RedirectStandardOutput = true,
        })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    [Fact]
    public void Scan_Pre1980_PreservesRealValue()
    {
        var date = new DateTime(1970, 6, 15, 12, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(Write("old.txt"), date);

        var found = Assert.Single(_fs.Scan([At("old.txt")], At("out.zip"), _warnings.Add));

        Assert.Equal(new DateTimeOffset(date), found.Entry.Modified);
    }

    [Fact]
    public async Task DisposeWithoutCommit_LeavesNothing()
    {
        await using (var output = _fs.CreateOutput(At("out.zip"), OverwritePolicy.Fail)!)
        {
            output.Stream.WriteByte(1);
            Assert.False(File.Exists(At("out.zip")));
        }

        Assert.Empty(Files());
    }

    [Fact]
    public async Task Commit_PublishesWithModifiedDateAndMode()
    {
        var date = new DateTimeOffset(2001, 2, 3, 4, 5, 6, TimeSpan.Zero);
        await using (var output = _fs.CreateOutput(At("a.txt"), OverwritePolicy.Fail)!)
        {
            output.Stream.WriteByte((byte)'a');
            output.Commit(date, 0b100_111_101_000); // setuid + 750
        }

        Assert.Equal(["a.txt"], Files());
        Assert.Equal("a", File.ReadAllText(At("a.txt")));
        Assert.Equal(date.UtcDateTime, File.GetLastWriteTimeUtc(At("a.txt")));
        if (!OperatingSystem.IsWindows())
            Assert.Equal((UnixFileMode)0b111_101_000, File.GetUnixFileMode(At("a.txt")));
    }

    [Fact]
    public void ExistingTarget_Fail_Throws_DestinationExists()
    {
        Write("out.zip", "old");

        var error = Assert.Throws<ZipflareException>(() => _fs.CreateOutput(At("out.zip"), OverwritePolicy.Fail));

        Assert.Equal(ErrorCode.DestinationExists, error.Code);
        Assert.Equal(["out.zip"], Files());
    }

    [Fact]
    public void ExistingTarget_Skip_ReturnsNull()
    {
        Write("out.zip", "old");

        Assert.Null(_fs.CreateOutput(At("out.zip"), OverwritePolicy.Skip));
        Assert.Equal(["out.zip"], Files());
    }

    [Fact]
    public async Task Overwrite_ReplacesOnlyOnCommit()
    {
        Write("out.zip", "old");

        await using (var output = _fs.CreateOutput(At("out.zip"), OverwritePolicy.Overwrite)!)
        {
            output.Stream.Write("new"u8);
            output.Stream.Flush();
            Assert.Equal("old", File.ReadAllText(At("out.zip")));
            output.Commit(null, null);
        }

        Assert.Equal("new", File.ReadAllText(At("out.zip")));
        Assert.Equal(["out.zip"], Files());
    }

    [Fact]
    public async Task TargetCreatedBeforeCommit_Fail_IsNotOverwritten()
    {
        var error = await Assert.ThrowsAsync<ZipflareException>(async () =>
        {
            await using var output = _fs.CreateOutput(At("out.zip"), OverwritePolicy.Fail)!;
            Write("out.zip", "theirs");
            output.Commit(null, null);
        });

        Assert.Equal(ErrorCode.DestinationExists, error.Code);
        Assert.Equal("theirs", File.ReadAllText(At("out.zip")));
        Assert.Equal(["out.zip"], Files());
    }

    [Fact]
    public async Task TargetCreatedBeforeCommit_Skip_IsKeptQuietly()
    {
        await using (var output = _fs.CreateOutput(At("out.zip"), OverwritePolicy.Skip)!)
        {
            Write("out.zip", "theirs");
            output.Commit(null, null);
        }

        Assert.Equal("theirs", File.ReadAllText(At("out.zip")));
        Assert.Equal(["out.zip"], Files());
    }

    [Fact]
    public async Task FailedCommit_LeavesNoTemporary()
    {
        await using var output = _fs.CreateOutput(At("out.zip"), OverwritePolicy.Overwrite)!;
        Write("out.zip/keep.txt");

        Assert.ThrowsAny<Exception>(() => output.Commit(null, null));

        Assert.Equal(["out.zip"], Files());
        Assert.True(File.Exists(At("out.zip/keep.txt")));
    }

    [Fact]
    public async Task CommitTwice_Throws()
    {
        await Save(At("a"), OverwritePolicy.Fail, "a");
        await using var output = _fs.CreateOutput(At("b"), OverwritePolicy.Fail)!;
        output.Commit(null, null);

        Assert.Throws<InvalidOperationException>(() => output.Commit(null, null));
        Assert.Equal(["a", "b"], Files());
    }

    [Fact]
    public void OpenRead_WorksWhileAnotherHandleWrites()
    {
        var path = Write("log.txt", "abc");
        using var writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);

        using var reader = new StreamReader(_fs.OpenRead(path));

        Assert.Equal("abc", reader.ReadToEnd());
    }

    [Fact]
    public void Scan_StopsWhenCancelled()
    {
        Write("dir/a.txt");

        Assert.Throws<OperationCanceledException>(
            () => _fs.Scan([At("dir")], At("out.zip"), _warnings.Add, ct: new CancellationToken(canceled: true)));
    }
}
