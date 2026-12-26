using Zipflare.Domain;
using Zipflare.Infrastructure.Volumes;

namespace Zipflare.Infrastructure.Tests;

public sealed class VolumeTests : IDisposable
{
    private const int Size = 100;

    private readonly string _folder = Directory.CreateTempSubdirectory("zipflare-").FullName;

    private string Base => Path.Combine(_folder, "x.zip");

    private static byte[] Data(int length, int seed = 1)
    {
        var data = new byte[length];
        new Random(seed).NextBytes(data);
        return data;
    }

    private string[] Names() =>
        [.. Directory.EnumerateFileSystemEntries(_folder).Select(p => Path.GetFileName(p)!).Order(StringComparer.Ordinal)];

    private byte[] ReadParts(int count) =>
        [.. Enumerable.Range(1, count).SelectMany(n => File.ReadAllBytes($"{Base}.{n:D3}"))];

    private void Old(params int[] parts)
    {
        foreach (var n in parts)
            File.WriteAllText($"{Base}.{n:D3}", $"old {n}");
    }

    private void AssertOld(params int[] parts)
    {
        foreach (var n in parts)
            Assert.Equal($"old {n}", File.ReadAllText($"{Base}.{n:D3}"));
    }

    private async Task Write(byte[] data, OverwritePolicy policy = OverwritePolicy.Fail)
    {
        await using var output = new VolumeOutputFile(Base, Size, policy);
        await output.Stream.WriteAsync(data);
        output.Commit(null, null);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(Size, 1)]
    [InlineData(Size + 1, 2)]
    [InlineData(1050, 11)]
    public async Task Write_SplitsIntoPartsOfTheVolumeSize(int length, int parts)
    {
        var data = Data(length);

        await using (var output = new VolumeOutputFile(Base, Size, OverwritePolicy.Fail))
        {
            // Uneven chunks, so writes straddle the boundaries; both the async and the sync path.
            for (var offset = 0; offset < length; offset += 2 * 37)
            {
                await output.Stream.WriteAsync(data.AsMemory(offset, Math.Min(37, length - offset)));
                if (offset + 37 < length)
                    output.Stream.Write(data.AsSpan(offset + 37, Math.Min(37, length - offset - 37)));
            }

            output.Commit(null, null);
        }

        Assert.Equal(Enumerable.Range(1, parts).Select(n => $"x.zip.{n:D3}"), Names());
        Assert.Equal(data, ReadParts(parts));
        Assert.All(Enumerable.Range(1, parts - 1), n => Assert.Equal(Size, new FileInfo($"{Base}.{n:D3}").Length));
    }

    [Fact]
    public async Task PartNumbers_GrowPastThreeDigits()
    {
        await Write(Data(1000 * Size + 1));

        Assert.True(File.Exists(Base + ".999"));
        Assert.Equal(1, new FileInfo(Base + ".1001").Length);
        using var stream = new VolumeReadStream(Base + ".001");
        Assert.Equal(1000 * Size + 1, stream.Length);
    }

    [Fact]
    public async Task Read_SeeksAcrossParts()
    {
        var data = Data(1050);
        await Write(data);
        using var stream = new VolumeReadStream(Base + ".001");

        Assert.Equal(data.Length, stream.Length);
        foreach (var (offset, length) in new[] { (950, 100), (0, 250), (199, 2), (500, 1), (1049, 1) })
        {
            stream.Position = offset;
            var buffer = new byte[length];
            await stream.ReadExactlyAsync(buffer);
            Assert.Equal(data[offset..(offset + length)], buffer);
            Assert.Equal(offset + length, stream.Position);
        }

        Assert.Equal(0, stream.Read(new byte[1]));
        Assert.Equal(1000, stream.Seek(-50, SeekOrigin.End));
    }

    [Fact]
    public async Task WithoutCommit_NothingIsLeft()
    {
        await using (var output = new VolumeOutputFile(Base, Size, OverwritePolicy.Fail))
            await output.Stream.WriteAsync(Data(350));

        Assert.Empty(Names());
    }

    [Fact]
    public async Task WithoutCommit_Overwrite_KeepsTheOldSet()
    {
        Old(1, 2);

        await using (var output = new VolumeOutputFile(Base, Size, OverwritePolicy.Overwrite))
            await output.Stream.WriteAsync(Data(350));

        Assert.Equal(["x.zip.001", "x.zip.002"], Names());
        AssertOld(1, 2);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(1000)]
    public void ExistingPart_UnderFail_IsDestinationExists(int part)
    {
        Old(part);

        var error = Assert.Throws<ZipflareException>(() => new VolumeOutputFile(Base, Size, OverwritePolicy.Fail));

        Assert.Equal(ErrorCode.DestinationExists, error.Code);
        Assert.True(VolumeOutputFile.Exists(Base));
        Assert.Contains(Path.GetFileName(VolumeOutputFile.Part(Base, part)), error.Message);
        Assert.Single(Names());
    }

    [Theory]
    [InlineData(OverwritePolicy.Fail)]
    [InlineData(OverwritePolicy.Skip)]
    public async Task PartAppearingBeforeCommit_IsKept(OverwritePolicy policy)
    {
        await using (var output = new VolumeOutputFile(Base, Size, policy))
        {
            await output.Stream.WriteAsync(Data(350));
            Old(2);
            if (policy == OverwritePolicy.Skip)
                output.Commit(null, null);
            else
                Assert.Equal(ErrorCode.DestinationExists, Assert.Throws<ZipflareException>(() => output.Commit(null, null)).Code);
        }

        Assert.Equal(["x.zip.002"], Names());
        AssertOld(2);
    }

    [Fact]
    public async Task Overwrite_RemovesStaleHigherParts()
    {
        Old(1, 2, 3, 4, 5);

        // Not parts of this output: another name, another padding, and a number far from the set.
        string[] unrelated = ["x.zip", "x.zip.01", "x.zip.0001", "x.zip.2024", "x.zip.001.bak", "y.zip.001"];
        foreach (var name in unrelated)
            File.WriteAllText(Path.Combine(_folder, name), name);
        var data = Data(150);

        await Write(data, OverwritePolicy.Overwrite);

        Assert.Equal([.. unrelated.Append("x.zip.001").Append("x.zip.002").Order(StringComparer.Ordinal)], Names());
        Assert.Equal(data, ReadParts(2));
    }

    [Fact]
    public async Task Overwrite_FailingHalfway_RestoresTheOldSet()
    {
        Old(2, 3, 4);
        Directory.CreateDirectory(Base + ".001"); // the last rename fails

        await using (var output = new VolumeOutputFile(Base, Size, OverwritePolicy.Overwrite))
        {
            await output.Stream.WriteAsync(Data(250));
            Assert.ThrowsAny<Exception>(() => output.Commit(null, null));
        }

        Assert.Equal(["x.zip.001", "x.zip.002", "x.zip.003", "x.zip.004"], Names());
        AssertOld(2, 3, 4);
    }

    [Fact]
    public async Task Rollback_ContinuesPastALockedBackup_AndNamesIt()
    {
        Old(2, 3, 4);
        Directory.CreateDirectory(Base + ".001"); // the last rename fails

        ZipflareException error;
        await using (var output = new VolumeOutputFile(Base, Size, OverwritePolicy.Overwrite)
        {
            Move = (source, destination) =>
            {
                if (destination == Base + ".003")
                    throw new IOException("locked");
                File.Move(source, destination);
            },
        })
        {
            await output.Stream.WriteAsync(Data(250));
            error = Assert.Throws<ZipflareException>(() => output.Commit(null, null));
        }

        var backup = Assert.Single(Directory.GetFiles(_folder, "*.tmp"));
        Assert.Equal("old 3", File.ReadAllText(backup));
        Assert.Equal(ErrorCode.Failure, error.Code);
        Assert.Contains(Path.GetFileName(backup), error.Message);
        Assert.NotNull(error.InnerException);
        Assert.NotEqual("locked", error.InnerException.Message);
        AssertOld(2, 4);
        Assert.False(File.Exists(Base + ".003"));
    }

    // A directory where a temporary was: deleting it throws on every system.
    private string BlockFirstTemporary()
    {
        var first = Assert.Single(Directory.GetFiles(_folder, "x.zip.001.*.tmp"));
        File.Delete(first);
        Directory.CreateDirectory(first);
        return Path.GetFileName(first);
    }

    [Fact]
    public async Task Discard_AttemptsEveryTemporary()
    {
        var output = new VolumeOutputFile(Base, Size, OverwritePolicy.Fail);
        await output.Stream.WriteAsync(Data(350));
        var blocked = BlockFirstTemporary();

        await output.DisposeAsync();

        Assert.Equal([blocked], Names());
    }

    [Fact]
    public async Task Discard_DoesNotMaskTheCommitError()
    {
        await using var output = new VolumeOutputFile(Base, Size, OverwritePolicy.Fail);
        await output.Stream.WriteAsync(Data(350));
        BlockFirstTemporary();
        Old(2);

        var error = Assert.Throws<ZipflareException>(() => output.Commit(null, null));

        Assert.Equal(ErrorCode.DestinationExists, error.Code);
        Assert.Equal(2, Names().Length); // the old part and what could not be deleted
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
