namespace Turbozip.Client.Tests;

public sealed class ProtocolTests
{
    [Fact]
    public void Parse_ReadsEveryEventType()
    {
        Assert.Equal(10, Protocol.Parse("""{"type":"start","v":1,"totalBytes":10}""").TotalBytes);

        var progress = Protocol.Parse("""{"type":"progress","v":1,"totalBytes":10,"bytes":4,"entry":"a/b","bytesPerSecond":7}""");
        Assert.Equal(("progress", 4L, 10L, "a/b", 7L),
            (progress.Type, progress.Bytes, progress.TotalBytes, progress.Entry, progress.BytesPerSecond));

        var entry = Protocol.Parse(
            """{"type":"entry","v":1,"name":"a\u00E7\u00E3o.txt","size":5,"compressedSize":3,"modified":"2026-01-02T03:04:06+00:00","encrypted":true}""");
        Assert.Equal(("ação.txt", 5L, 3L, true), (entry.Name, entry.Size, entry.CompressedSize, entry.Encrypted));
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 6, TimeSpan.Zero), entry.Modified);

        Assert.Equal("careful", Protocol.Parse("""{"type":"warning","v":1,"message":"careful"}""").Message);

        var error = Protocol.Parse("""{"type":"error","v":1,"code":"wrongPassword","message":"no"}""");
        Assert.Equal(("wrongPassword", "no"), (error.Code, error.Message));

        Assert.Equal(12, Protocol.Parse("""{"type":"done","v":1,"elapsedMs":12}""").ElapsedMs);
    }

    [Fact]
    public void Parse_IgnoresUnknownFieldsAndTypes()
    {
        var line = Protocol.Parse("""{"type":"heartbeat","v":1,"extra":{"a":[1]}}""");

        Assert.Equal("heartbeat", line.Type);
    }

    [Theory]
    [InlineData("""{"type":"done","v":2}""")]
    [InlineData("""{"type":"done"}""")]
    [InlineData("""{"v":1}""")]
    [InlineData("""{"type":"start","v":1,"totalBytes":"many"}""")]
    [InlineData("[1]")]
    [InlineData("Unhandled exception")]
    public void Parse_Rejects_QuotingTheLine(string line)
    {
        var error = Assert.Throws<TurbozipException>(() => Protocol.Parse(line));

        Assert.Contains(line, error.Message);
    }

    [Theory]
    [InlineData("failure", typeof(TurbozipException), TurbozipErrorCode.Failure)]
    [InlineData("usage", typeof(TurbozipUsageException), TurbozipErrorCode.Usage)]
    [InlineData("wrongPassword", typeof(WrongPasswordException), TurbozipErrorCode.WrongPassword)]
    [InlineData("corruptArchive", typeof(CorruptArchiveException), TurbozipErrorCode.CorruptArchive)]
    [InlineData("unsupportedFeature", typeof(UnsupportedFeatureException), TurbozipErrorCode.UnsupportedFeature)]
    [InlineData("unsafePath", typeof(UnsafePathException), TurbozipErrorCode.UnsafePath)]
    [InlineData("destinationExists", typeof(DestinationExistsException), TurbozipErrorCode.DestinationExists)]
    public void ToException_MapsEveryCode(string code, Type type, TurbozipErrorCode expected)
    {
        var error = Assert.IsAssignableFrom<TurbozipException>(Protocol.ToException(code, "why", 1, default));

        Assert.Equal(type, error.GetType());
        Assert.Equal((expected, "why", 1), (error.Code, error.Message, error.ExitCode));
    }

    [Fact]
    public void ToException_Cancelled_IsOperationCanceled_WithTheCallersToken()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        var error = Assert.IsType<OperationCanceledException>(Protocol.ToException("cancelled", "why", 5, cancel.Token));

        Assert.Equal(cancel.Token, error.CancellationToken);
    }

    [Fact]
    public void ToException_UnknownCode_IsAFailureThatNamesIt()
    {
        var error = Assert.IsType<TurbozipException>(Protocol.ToException("novoCodigo", "why", 1, default));

        Assert.Equal(TurbozipErrorCode.Failure, error.Code);
        Assert.Contains("novoCodigo", error.Message);
    }
}
