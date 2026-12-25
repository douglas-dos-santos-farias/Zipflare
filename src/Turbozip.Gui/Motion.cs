using System.Runtime.InteropServices;

namespace Turbozip.Gui;

public static class Motion
{
    private const uint GetClientAreaAnimation = 0x1042;

    /// <summary>False when the user turned "Animation effects" off in Windows. Linux has no setting common to every desktop.</summary>
    public static bool IsEnabled { get; } =
        !OperatingSystem.IsWindows() || !SystemParametersInfoW(GetClientAreaAnimation, 0, out var enabled, 0) || enabled != 0;

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoW(uint action, uint parameter, out int value, uint update);
}
