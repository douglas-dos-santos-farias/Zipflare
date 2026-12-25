using System;
using System.Collections.Generic;
using System.Threading;

namespace Turbozip.Client;

/// <summary>What to do when the destination already exists.</summary>
public enum ExistingFiles
{
    Fail,
    Overwrite,
    Skip,
}

public sealed class TurbozipClientOptions
{
    /// <summary>The turbozip executable to run; null to use the one shipped with the package.</summary>
    public string? ExecutablePath { get; set; }

    private TimeSpan _cancelTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long a cancelled operation may take to stop by itself before the process is killed;
    /// <see cref="Timeout.InfiniteTimeSpan"/> to never kill it.
    /// </summary>
    public TimeSpan CancelTimeout
    {
        get => _cancelTimeout;
        // What a timer takes: anything else would throw later, out of the caller's Cancel().
        set => _cancelTimeout = value == Timeout.InfiniteTimeSpan || (value >= TimeSpan.Zero && value.TotalMilliseconds <= int.MaxValue)
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "Not a timeout.");
    }
}

/// <summary>What is left null takes the default of the command line.</summary>
public sealed class CompressOptions
{
    public int? Level { get; set; }

    public int? Threads { get; set; }

    public long? BlockSize { get; set; }

    public long? VolumeSize { get; set; }

    public string? Password { get; set; }

    public ExistingFiles ExistingFiles { get; set; }
}

public sealed class ExtractOptions
{
    public string? Password { get; set; }

    public ExistingFiles ExistingFiles { get; set; }

    public int? Threads { get; set; }

    /// <summary>Extract only these entries or folders; null for everything. An empty selection is refused.</summary>
    public IReadOnlyCollection<string>? Include { get; set; }
}
