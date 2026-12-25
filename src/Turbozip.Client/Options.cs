using System;
using System.Collections.Generic;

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

    /// <summary>How long a cancelled operation may take to stop by itself before the process is killed.</summary>
    public TimeSpan CancelTimeout { get; set; } = TimeSpan.FromSeconds(10);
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
