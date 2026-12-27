using System;

namespace Zipflare.Client;

public enum ZipflareErrorCode
{
    Failure,
    Usage,
    WrongPassword,
    CorruptArchive,
    UnsupportedFeature,
    UnsafePath,
    DestinationExists,
}

/// <summary>What zipflare reported, or its failure to report anything.</summary>
public class ZipflareException : Exception
{
    internal ZipflareException(ZipflareErrorCode code, string message, int? exitCode = null, Exception? inner = null)
        : base(message, inner) => (Code, ExitCode) = (code, exitCode);

    public ZipflareErrorCode Code { get; }

    public int? ExitCode { get; }
}

public sealed class ZipflareUsageException : ZipflareException
{
    internal ZipflareUsageException(string message, int? exitCode)
        : base(ZipflareErrorCode.Usage, message, exitCode)
    {
    }
}

public sealed class WrongPasswordException : ZipflareException
{
    internal WrongPasswordException(string message, int? exitCode)
        : base(ZipflareErrorCode.WrongPassword, message, exitCode)
    {
    }
}

public sealed class CorruptArchiveException : ZipflareException
{
    internal CorruptArchiveException(string message, int? exitCode)
        : base(ZipflareErrorCode.CorruptArchive, message, exitCode)
    {
    }
}

public sealed class UnsupportedFeatureException : ZipflareException
{
    internal UnsupportedFeatureException(string message, int? exitCode)
        : base(ZipflareErrorCode.UnsupportedFeature, message, exitCode)
    {
    }
}

public sealed class UnsafePathException : ZipflareException
{
    internal UnsafePathException(string message, int? exitCode)
        : base(ZipflareErrorCode.UnsafePath, message, exitCode)
    {
    }
}

public sealed class DestinationExistsException : ZipflareException
{
    internal DestinationExistsException(string message, int? exitCode)
        : base(ZipflareErrorCode.DestinationExists, message, exitCode)
    {
    }
}
