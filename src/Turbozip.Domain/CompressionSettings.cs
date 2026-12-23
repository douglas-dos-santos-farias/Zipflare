namespace Turbozip.Domain;

public record CompressionSettings(int Level = 6, int? Threads = null, int BlockSize = 1 << 20, long? VolumeSize = null)
{
    public const int MinBlockSize = 64 * 1024;
    public const int MaxBlockSize = 16 * 1024 * 1024;
    public const long MinVolumeSize = 64 * 1024;
    public const int MaxThreads = 1024;

    // Get-only, so "with" cannot bypass the checks.
    public int Level { get; } = Level is >= 0 and <= 9 ? Level : throw Invalid("Level must be between 0 and 9.");

    public int? Threads { get; } = Threads is null or (>= 1 and <= MaxThreads)
        ? Threads
        : throw Invalid("Threads must be between 1 and 1024.");

    public int BlockSize { get; } = BlockSize is >= MinBlockSize and <= MaxBlockSize
        ? BlockSize
        : throw Invalid("Block size must be between 64 KiB and 16 MiB.");

    public long? VolumeSize { get; } = VolumeSize is null or >= MinVolumeSize
        ? VolumeSize
        : throw Invalid("Volume size must be at least 64 KiB.");

    public int DegreeOfParallelism => Threads ?? Math.Min(Environment.ProcessorCount, MaxThreads);

    private static TurbozipException Invalid(string message) => new(ErrorCode.Usage, message);
}
