namespace Turbozip.Domain;

public enum ErrorCode
{
    Failure,
    Usage,
    WrongPassword,
    CorruptArchive,
    UnsupportedFeature,
    UnsafePath,
    DestinationExists,
    Cancelled,
}

public sealed class TurbozipException(ErrorCode code, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public ErrorCode Code { get; } = code;
}
