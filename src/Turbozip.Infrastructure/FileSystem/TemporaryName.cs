namespace Turbozip.Infrastructure.FileSystem;

internal static class TemporaryName
{
    // A caller that may kill this process names its run here, to tell its temporaries from anyone else's.
    private static readonly string Run =
        Environment.GetEnvironmentVariable("TURBOZIP_RUN_ID") is { Length: 16 } id && id.All(char.IsAsciiHexDigitLower)
            ? id
            : "";

    /// <summary><c>path.32hex.tmp</c>, the 32 starting with the caller's run.</summary>
    public static string For(string path) => $"{path}.{Run}{Guid.NewGuid().ToString("N")[Run.Length..]}.tmp";
}
