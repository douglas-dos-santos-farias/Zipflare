using System;
using System.Text.Json;
using System.Threading;

namespace Turbozip.Client;

/// <summary>One line of the <c>--json</c> protocol; what a type does not carry is null.</summary>
internal sealed class CliEvent
{
    public string Type { get; set; } = "";
    public long? TotalBytes { get; set; }
    public long? Bytes { get; set; }
    public string? Entry { get; set; }
    public long? BytesPerSecond { get; set; }
    public string? Name { get; set; }
    public long? Size { get; set; }
    public long? CompressedSize { get; set; }
    public DateTimeOffset? Modified { get; set; }
    public bool? Encrypted { get; set; }
    public string? Code { get; set; }
    public string? Message { get; set; }
    public long? ElapsedMs { get; set; }
}

internal static class Protocol
{
    private const int Version = 1;

    public static CliEvent Parse(string line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.GetProperty("v").GetInt32() != Version)
                throw Unreadable(line, null);

            return new CliEvent
            {
                Type = root.GetProperty("type").GetString() ?? throw Unreadable(line, null),
                TotalBytes = Number(root, "totalBytes"),
                Bytes = Number(root, "bytes"),
                Entry = Text(root, "entry"),
                BytesPerSecond = Number(root, "bytesPerSecond"),
                Name = Text(root, "name"),
                Size = Number(root, "size"),
                CompressedSize = Number(root, "compressedSize"),
                Modified = root.TryGetProperty("modified", out var modified) ? modified.GetDateTimeOffset() : null,
                Encrypted = root.TryGetProperty("encrypted", out var encrypted) ? encrypted.GetBoolean() : null,
                Code = Text(root, "code"),
                Message = Text(root, "message"),
                ElapsedMs = Number(root, "elapsedMs"),
            };
        }
        // What JsonDocument throws for text that is not JSON, a missing property or one of another kind.
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException
            or System.Collections.Generic.KeyNotFoundException)
        {
            throw Unreadable(line, e);
        }
    }

    public static Exception ToException(string code, string message, int exitCode, CancellationToken ct) => code switch
    {
        "cancelled" => new OperationCanceledException(message, ct),
        "usage" => new TurbozipUsageException(message, exitCode),
        "wrongPassword" => new WrongPasswordException(message, exitCode),
        "corruptArchive" => new CorruptArchiveException(message, exitCode),
        "unsupportedFeature" => new UnsupportedFeatureException(message, exitCode),
        "unsafePath" => new UnsafePathException(message, exitCode),
        "destinationExists" => new DestinationExistsException(message, exitCode),
        "failure" => new TurbozipException(TurbozipErrorCode.Failure, message, exitCode),
        _ => new TurbozipException(TurbozipErrorCode.Failure, $"{message} (code '{code}')", exitCode),
    };

    private static long? Number(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) ? value.GetInt64() : null;

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) ? value.GetString() : null;

    private static TurbozipException Unreadable(string line, Exception? inner) =>
        new(TurbozipErrorCode.Failure, $"Not turbozip protocol {Version}: {line}", inner: inner);
}
