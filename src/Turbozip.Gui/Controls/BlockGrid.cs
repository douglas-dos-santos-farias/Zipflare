using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Turbozip.Gui.Controls;

/// <summary>
/// The progress bar, drawn as the blocks the input is cut into. They grow as they fill and warm up from left to right.
/// It only moves when there is something to show: a new fraction, the end, or the pointer when it follows it.
/// </summary>
public sealed class BlockGrid : Control
{
    /// <summary>How many blocks are growing at once.</summary>
    private const double Front = 26;

    private const double WaveSeconds = 0.9;

    /// <summary>How far from the pointer blocks light up.</summary>
    private const double Reach = 150;

    public static readonly StyledProperty<double> FractionProperty = AvaloniaProperty.Register<BlockGrid, double>(nameof(Fraction));
    public static readonly StyledProperty<Color> FromProperty = AvaloniaProperty.Register<BlockGrid, Color>(nameof(From));
    public static readonly StyledProperty<Color> ToProperty = AvaloniaProperty.Register<BlockGrid, Color>(nameof(To));
    public static readonly StyledProperty<IBrush?> EmptyProperty = AvaloniaProperty.Register<BlockGrid, IBrush?>(nameof(Empty));
    public static readonly StyledProperty<bool> IsDoneProperty = AvaloniaProperty.Register<BlockGrid, bool>(nameof(IsDone));

    private double _shown;
    private double _wave = 1;
    private TimeSpan? _lastFrame;
    private bool _isMoving;
    private Point? _pointer;
    private double[] _heat = [];
    private double _rest = 1;

    static BlockGrid() => AffectsRender<BlockGrid>(FromProperty, ToProperty, EmptyProperty);

    public double Fraction
    {
        get => GetValue(FractionProperty);
        set => SetValue(FractionProperty, value);
    }

    /// <summary>The color of the first column; the last one is <see cref="To"/>.</summary>
    public Color From
    {
        get => GetValue(FromProperty);
        set => SetValue(FromProperty, value);
    }

    public Color To
    {
        get => GetValue(ToProperty);
        set => SetValue(ToProperty, value);
    }

    public IBrush? Empty
    {
        get => GetValue(EmptyProperty);
        set => SetValue(EmptyProperty, value);
    }

    /// <summary>Turning true sends one wave across the blocks.</summary>
    public bool IsDone
    {
        get => GetValue(IsDoneProperty);
        set => SetValue(IsDoneProperty, value);
    }

    /// <summary>0 for as many as fit.</summary>
    public int Rows { get; set; }

    public double Cell { get; set; } = 14;

    public double Gap { get; set; } = 4;

    /// <summary>Blocks gather from the right, loose at first, instead of in reading order.</summary>
    public bool Gathers { get; set; }

    /// <summary>With the pointer over the blocks, only those around it are lit; without it they rest at the fraction.</summary>
    public bool FollowsPointer { get; set; }

    /// <summary>False to show a new fraction at once.</summary>
    public bool Moves { get; set; } = true;

    /// <summary>How full a block is, 0 to 1; <paramref name="order"/> is its turn, from 0 to just under 1.</summary>
    public static double Level(double order, double fraction, int cells)
    {
        var front = Math.Min(Front / cells, 0.5);
        return Math.Clamp((Math.Clamp(fraction, 0, 1) * (1 + front) - order) / front, 0, 1);
    }

    protected override Size MeasureOverride(Size availableSize) => new(
        double.IsFinite(availableSize.Width) ? availableSize.Width : 0,
        Rows > 0 ? Rows * (Cell + Gap) - Gap : 0);

    public override void Render(DrawingContext context)
    {
        var (columns, rows, step, pitch) = Layout();
        var radius = Cell * 0.24;

        for (var column = 0; column < columns; column++)
        {
            var across = columns > 1 ? (double)column / (columns - 1) : 0;
            var crest = _wave < 1 ? Math.Exp(-Math.Pow((across - (_wave * 1.4 - 0.2)) / 0.07, 2)) : 0;
            var color = Mix(Mix(From, To, across), Colors.White, crest * 0.45);
            var full = new ImmutableSolidColorBrush(color);
            for (var row = 0; row < rows; row++)
            {
                var level = LevelOf(row, column, rows, columns);
                var cell = new Rect(column * step, row * pitch - crest * Gap, Cell, Cell);
                if (level < 1 && Empty is { } empty)
                    context.DrawRectangle(empty, null, cell, radius, radius);
                if (level <= 0)
                    continue;

                var brush = level < 1 ? new ImmutableSolidColorBrush(color, level) : full;
                context.DrawRectangle(brush, null, cell.Deflate(Cell * 0.3 * (1 - level)), radius, radius);
            }
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (FollowsPointer && TopLevel.GetTopLevel(this) is { } top)
        {
            // A page opens on its resting state: filling up would look like progress.
            _shown = Fraction;
            top.AddHandler(PointerMovedEvent, OnPointerMovedInWindow, RoutingStrategies.Tunnel);
            top.PointerExited += OnPointerLeftWindow;
        }

        Move();
    }

    private void OnPointerMovedInWindow(object? sender, PointerEventArgs e) => Follow(new Rect(Bounds.Size).Contains(e.GetPosition(this)) ? e.GetPosition(this) : null);

    private void OnPointerLeftWindow(object? sender, PointerEventArgs e) => Follow(null);

    private void Follow(Point? pointer)
    {
        _pointer = pointer;
        Move();
    }

    /// <summary>How lit the block at a point is now, 0 to 1.</summary>
    public double LevelAt(Point point)
    {
        var (columns, rows, step, pitch) = Layout();
        return LevelOf(
            Math.Clamp((int)(point.Y / pitch), 0, rows - 1), Math.Clamp((int)(point.X / step), 0, columns - 1), rows, columns);
    }

    private double LevelOf(int row, int column, int rows, int columns)
    {
        var index = row * columns + column;
        var cells = rows * columns;
        var across = columns > 1 ? (double)column / (columns - 1) : 0;
        var order = Gathers ? 0.7 * (1 - across) + 0.3 * Scatter(row * 131 + column) : (double)index / cells;
        return Math.Max(Level(order, _shown, cells) * _rest, index < _heat.Length ? _heat[index] : 0);
    }

    private (int Columns, int Rows, double Step, double Pitch) Layout()
    {
        var pitch = Cell + Gap;
        var columns = Math.Max(1, (int)((Bounds.Width + Gap) / pitch));
        var rows = Rows > 0 ? Rows : Math.Max(1, (int)((Bounds.Height + Gap) / pitch));
        // Whatever is left over goes between the columns, so both edges line up with the rest of the page.
        return (columns, rows, columns > 1 ? (Bounds.Width - Cell) / (columns - 1) : pitch, pitch);
    }

    /// <summary>Quick to light up, slow to fade: a trail. True while anything still changes.</summary>
    private bool Warm(double seconds)
    {
        if (!FollowsPointer)
            return false;

        var (columns, rows, step, pitch) = Layout();
        if (_heat.Length != columns * rows)
            _heat = new double[columns * rows];

        var rest = _pointer is null ? 1.0 : 0;
        _rest += (rest - _rest) * (1 - Math.Exp(-seconds * 7));
        if (Math.Abs(rest - _rest) < 0.005)
            _rest = rest;

        var changes = _rest != rest;
        for (var i = 0; i < _heat.Length; i++)
        {
            var target = 0.0;
            if (_pointer is { } pointer)
            {
                var center = new Point(i % columns * step + Cell / 2, i / columns * pitch + Cell / 2);
                var near = Math.Max(0, 1 - Point.Distance(center, pointer) / Reach);
                target = near * near * (3 - 2 * near);
            }

            var left = target - _heat[i];
            if (Math.Abs(left) < 0.005)
            {
                _heat[i] = target;
                continue;
            }

            _heat[i] += left * (1 - Math.Exp(-seconds * (left > 0 ? 16 : 3.5)));
            changes = true;
        }

        return changes;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _isMoving = false;
        if (FollowsPointer && e.RootVisual is TopLevel top)
        {
            top.RemoveHandler(PointerMovedEvent, OnPointerMovedInWindow);
            top.PointerExited -= OnPointerLeftWindow;
        }

        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FractionProperty)
        {
            AutomationProperties.SetName(this, $"{(int)(Math.Clamp(Fraction, 0, 1) * 100)} percent done");
            Move();
        }
        else if (change.Property == IsDoneProperty && IsDone && Moves && Motion.IsEnabled)
        {
            _wave = 0;
            Move();
        }
    }

    private void Move()
    {
        if (!Moves || !Motion.IsEnabled)
        {
            _shown = Fraction;
            Warm(double.PositiveInfinity);
            InvalidateVisual();
            return;
        }

        if (_isMoving || TopLevel.GetTopLevel(this) is not { } top)
            return;

        _isMoving = true;
        _lastFrame = null;
        top.RequestAnimationFrame(OnFrame);
    }

    private void OnFrame(TimeSpan now)
    {
        if (!_isMoving || TopLevel.GetTopLevel(this) is not { } top)
            return;

        // A stall must not turn into a jump.
        var seconds = Math.Min((now - (_lastFrame ?? now)).TotalSeconds, 0.05);
        _lastFrame = now;
        _shown += (Fraction - _shown) * (1 - Math.Exp(-seconds * 7));
        if (Math.Abs(Fraction - _shown) < 0.0005)
            _shown = Fraction;
        _wave = Math.Min(1, _wave + seconds / WaveSeconds);
        var warms = Warm(seconds);
        InvalidateVisual();

        _isMoving = _shown != Fraction || _wave < 1 || warms;
        if (_isMoving)
            top.RequestAnimationFrame(OnFrame);
    }

    /// <summary>Always the same number between 0 and 1 for the same seed.</summary>
    private static double Scatter(int seed)
    {
        var value = Math.Sin(seed * 12.9898) * 43758.5453;
        return value - Math.Floor(value);
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}
