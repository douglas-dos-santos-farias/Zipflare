using Zipflare.Domain;

namespace Zipflare.Gui.ViewModels;

/// <summary>The threads drop-down: every core first, then 1 up to the machine's cores.</summary>
public static class ThreadChoices
{
    private static readonly int Cores = Math.Min(Environment.ProcessorCount, CompressionSettings.MaxThreads);

    public static IReadOnlyList<string> Items { get; } =
        [$"All ({Cores})", .. Enumerable.Range(1, Cores).Select(n => n.ToString())];

    /// <summary>What the engine takes: null is its own default, every core.</summary>
    public static int? Value(int index) => index > 0 ? index : null;
}
