using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Turbozip.Gui.ViewModels;

namespace Turbozip.Gui.Views;

public partial class OperationView : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };

    public OperationView()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => (DataContext as OperationViewModel)?.Refresh();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _timer.Stop();
        base.OnDetachedFromVisualTree(e);
    }
}
