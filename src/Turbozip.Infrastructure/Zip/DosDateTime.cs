namespace Turbozip.Infrastructure.Zip;

/// <summary>MS-DOS date and time: local time, two-second precision, years 1980 to 2107.</summary>
internal static class DosDateTime
{
    private static readonly DateTime Min = new(1980, 1, 1);
    private static readonly DateTime Max = new(2107, 12, 31, 23, 59, 58);

    /// <summary>Date in the high word, time in the low one; out of range values are clamped.</summary>
    public static uint From(DateTimeOffset value)
    {
        var local = value.LocalDateTime;
        var t = local < Min ? Min : local > Max ? Max : local;
        return (uint)(((t.Year - 1980) << 25) | (t.Month << 21) | (t.Day << 16)
            | (t.Hour << 11) | (t.Minute << 5) | (t.Second / 2));
    }
}
