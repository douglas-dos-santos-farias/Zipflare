using System;

namespace Turbozip.Client;

public enum TurbozipErrorCode
{
    Failure,
    Usage,
    WrongPassword,
    CorruptArchive,
    UnsupportedFeature,
    UnsafePath,
    DestinationExists,
}

/// <summary>What turbozip reported, or its failure to report anything.</summary>
public class TurbozipException : Exception
{
    internal TurbozipException(TurbozipErrorCode code, string message, int? exitCode = null, Exception? inner = null)
        : base(message, inner) => (Code, ExitCode) = (code, exitCode);

    public TurbozipErrorCode Code { get; }

    public int? ExitCode { get; }
}

public sealed class TurbozipUsageException : TurbozipException
{
    internal TurbozipUsageException(string message, int? exitCode)
        : base(TurbozipErrorCode.Usage, message, exitCode)
    {
    }
}

public sealed class WrongPasswordException : TurbozipException
{
    internal WrongPasswordException(string message, int? exitCode)
        : base(TurbozipErrorCode.WrongPassword, message, exitCode)
    {
    }
}

public sealed class CorruptArchiveException : TurbozipException
{
    internal CorruptArchiveException(string message, int? exitCode)
        : base(TurbozipErrorCode.CorruptArchive, message, exitCode)
    {
    }
}

public sealed class UnsupportedFeatureException : TurbozipException
{
    internal UnsupportedFeatureException(string message, int? exitCode)
        : base(TurbozipErrorCode.UnsupportedFeature, message, exitCode)
    {
    }
}

public sealed class UnsafePathException : TurbozipException
{
    internal UnsafePathException(string message, int? exitCode)
        : base(TurbozipErrorCode.UnsafePath, message, exitCode)
    {
    }
}

public sealed class DestinationExistsException : TurbozipException
{
    internal DestinationExistsException(string message, int? exitCode)
        : base(TurbozipErrorCode.DestinationExists, message, exitCode)
    {
    }
}
