using System.Globalization;

namespace Zipflare.Gui;

public static class Format
{
    public static string Size(long bytes)
    {
        string[] units = ["B", "KiB", "MiB", "GiB", "TiB", "PiB", "EiB"];
        double value = bytes;
        var unit = 0;
        for (; value >= 1024; unit++)
            value /= 1024;

        // One decimal from GiB up, where a whole unit is a lot.
        return value.ToString(unit >= 3 ? "0.0" : "0", CultureInfo.InvariantCulture) + " " + units[unit];
    }

    public static string Duration(TimeSpan time) => time switch
    {
        { TotalHours: >= 1 } => string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalHours} h {time.Minutes:00} min"),
        { TotalMinutes: >= 1 } => string.Create(CultureInfo.InvariantCulture, $"{time.Minutes} min {time.Seconds} s"),
        // Something that did run never took "0 s".
        { Ticks: > 0, TotalSeconds: < 1 } => "1 s",
        _ => string.Create(CultureInfo.InvariantCulture, $"{time.Seconds} s"),
    };
}
