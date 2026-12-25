using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;

namespace Turbozip.Gui.Controls;

/// <summary>The progress bar, drawn as the blocks the input is cut into, filling in reading order.</summary>
public sealed class BlockGrid : Control
{
    public static readonly StyledProperty<double> FractionProperty = AvaloniaProperty.Register<BlockGrid, double>(nameof(Fraction));
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<BlockGrid, IBrush?>(nameof(Fill));
    public static readonly StyledProperty<IBrush?> EmptyProperty = AvaloniaProperty.Register<BlockGrid, IBrush?>(nameof(Empty));

    static BlockGrid() => AffectsRender<BlockGrid>(FractionProperty, FillProperty, EmptyProperty);

    public double Fraction
    {
        get => GetValue(FractionProperty);
        set => SetValue(FractionProperty, value);
    }

    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public IBrush? Empty
    {
        get => GetValue(EmptyProperty);
        set => SetValue(EmptyProperty, value);
    }

    public int Rows { get; set; } = 12;

    public double Cell { get; set; } = 14;

    public double Gap { get; set; } = 3;

    public static int FilledCells(double fraction, int cells) => (int)(Math.Clamp(fraction, 0, 1) * cells);

    protected override Size MeasureOverride(Size availableSize) => new(
        double.IsFinite(availableSize.Width) ? availableSize.Width : 0,
        Rows * (Cell + Gap) - Gap);

    public override void Render(DrawingContext context)
    {
        var columns = Math.Max(1, (int)((Bounds.Width + Gap) / (Cell + Gap)));
        var filled = FilledCells(Fraction, columns * Rows);
        for (var i = 0; i < columns * Rows; i++)
        {
            if ((i < filled ? Fill : Empty) is { } brush)
                context.FillRectangle(brush, new Rect((i % columns) * (Cell + Gap), (i / columns) * (Cell + Gap), Cell, Cell));
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FractionProperty)
            AutomationProperties.SetName(this, $"{(int)(Math.Clamp(Fraction, 0, 1) * 100)} percent done");
    }
}
