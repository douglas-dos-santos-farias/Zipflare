using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Zipflare.Application.UseCases;
using Zipflare.Domain;

namespace Zipflare.Cli;

/// <summary>One line of the <c>--json</c> protocol; only the fields of its type are written.</summary>
internal sealed record Event(string Type)
{
    public int V => 1;
    public long? TotalBytes { get; init; }
    public long? Bytes { get; init; }
    public string? Entry { get; init; }
    public long? BytesPerSecond { get; init; }
    public string? Name { get; init; }
    public long? Size { get; init; }
    public long? CompressedSize { get; init; }
    public DateTimeOffset? Modified { get; init; }
    public bool? Encrypted { get; init; }
    public string? Code { get; init; }
    public string? Message { get; init; }
    public long? ElapsedMs { get; init; }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(Event))]
internal sealed partial class EventJson : JsonSerializerContext;

/// <summary>
/// With <c>--json</c>, every line of stdout is an <see cref="Event"/>; otherwise results go to stdout and the rest to
/// stderr. Thread safe.
/// </summary>
internal sealed class Reporter(bool json) : IProgress<ProgressInfo>
{
    private const int ProgressInterval = 100; // ms

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Lock _gate = new();
    private long _lastProgress = -ProgressInterval;
    private long _startedAt;
    private bool _started;
    private bool _progressLine;
    private ProgressInfo? _latest;

    /// <summary>The first report of an operation, made before any work, is its <c>start</c>.</summary>
    public void Report(ProgressInfo value)
    {
        lock (_gate)
        {
            if (!_started)
            {
                Start(value.TotalBytes);
                return;
            }

            _latest = value;
            var now = _clock.ElapsedMilliseconds;
            if (now - _lastProgress < ProgressInterval)
                return;
            _lastProgress = now;

            var speed = Speed(value.ProcessedBytes, now);
            if (json)
            {
                Write(new Event("progress")
                {
                    Bytes = value.ProcessedBytes,
                    TotalBytes = value.TotalBytes,
                    Entry = value.CurrentEntry,
                    BytesPerSecond = speed,
                });
            }
            else
            {
                Draw(value.ProcessedBytes, value.TotalBytes, speed);
            }
        }
    }

    public void Start(long totalBytes)
    {
        lock (_gate)
        {
            _started = true;
            _startedAt = _clock.ElapsedMilliseconds;
            if (json)
                Write(new Event("start") { TotalBytes = totalBytes });
        }
    }

    public void Entry(ArchiveEntry entry)
    {
        var encrypted = entry.Encryption != EntryEncryption.None;
        lock (_gate)
        {
            if (json)
            {
                Write(new Event("entry")
                {
                    Name = entry.Name,
                    Size = entry.Size,
                    CompressedSize = entry.CompressedSize,
                    Modified = entry.Modified,
                    Encrypted = encrypted,
                });
                return;
            }

            // "*" needs a password; "!" uses an encryption that cannot be read.
            var mark = !entry.HasSupportedEncryption ? '!' : encrypted ? '*' : ' ';
            Console.Out.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{entry.Size,15} {entry.CompressedSize,15}  {entry.Modified:yyyy-MM-dd HH:mm} {mark} {Printable(entry.Name)}"));
        }
    }

    public void Warning(string message)
    {
        lock (_gate)
        {
            if (json)
                Write(new Event("warning") { Message = message });
            else
                WriteError($"warning: {message}");
        }
    }

    public void Error(ErrorCode code, string message)
    {
        lock (_gate)
        {
            if (json)
                Write(new Event("error") { Code = JsonNamingPolicy.CamelCase.ConvertName(code.ToString()), Message = message });
            else
                WriteError($"error: {message}");
        }
    }

    public void Done()
    {
        lock (_gate)
        {
            // Nothing was reported when there was nothing to do, such as a skipped destination.
            if (!_started)
                Start(0);

            if (json)
                Write(new Event("done") { ElapsedMs = _clock.ElapsedMilliseconds });
            else
            {
                // The throttle may have swallowed the last report.
                if (_latest is { } last)
                    Draw(last.ProcessedBytes, last.TotalBytes, Speed(last.ProcessedBytes, _clock.ElapsedMilliseconds));
                if (_progressLine)
                    Console.Error.WriteLine();
            }
        }
    }

    private long Speed(long bytes, long now) => (long)(bytes * 1000.0 / Math.Max(1, now - _startedAt));

    // The serializer escapes everything beyond ASCII, so the console's encoding does not matter.
    private static void Write(Event line)
    {
        Console.Out.Write(JsonSerializer.Serialize(line, EventJson.Default.Event));
        Console.Out.Write('\n');
        Console.Out.Flush();
    }

    private void Draw(long bytes, long total, long speed)
    {
        const double MiB = 1 << 20;
        var percent = total > 0 ? (int)(bytes * 100.0 / total) : 100;
        Console.Error.Write(string.Create(
            CultureInfo.InvariantCulture,
            $"\r{percent,3}%  {bytes / MiB:F1} of {total / MiB:F1} MiB  {speed / MiB:F1} MiB/s   "));
        _progressLine = true;
    }

    private void WriteError(string message)
    {
        if (_progressLine)
            Console.Error.WriteLine();
        _progressLine = false;
        Console.Error.WriteLine(Printable(message));
    }

    /// <summary>Names come from archives: their control characters must not drive the terminal.</summary>
    private static string Printable(string text) =>
        string.Create(text.Length, text, static (span, source) =>
        {
            for (var i = 0; i < span.Length; i++)
                span[i] = char.IsControl(source[i]) ? '?' : source[i];
        });
}
