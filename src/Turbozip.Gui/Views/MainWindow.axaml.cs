using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Turbozip.Gui.Services;
using Turbozip.Gui.ViewModels;

namespace Turbozip.Gui.Views;

public partial class MainWindow : Window
{
    // For the designer, which wants a constructor without parameters.
    public MainWindow() : this(StartRequest.Nothing)
    {
    }

    public MainWindow(StartRequest request, IDefaultApp? defaultApp = null)
    {
        InitializeComponent();
        DataContext = new MainViewModel(Engine.Create(), new WindowDialogs(this), defaultApp ?? new DefaultApp());
        Classes.Set("motion", Motion.IsEnabled);
        Pages.PageTransition = Motion.IsEnabled ? new CrossFade(TimeSpan.FromMilliseconds(180)) : null;
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            // What is dropped during an operation is ignored: do not invite it.
            var accepts = e.DataTransfer.Contains(DataFormat.File) && !ViewModel.IsBusy;
            e.DragEffects = accepts ? DragDropEffects.Copy : DragDropEffects.None;
            Classes.Set("dropping", accepts);
        });
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => Classes.Set("dropping", false));
        AddHandler(DragDrop.DropEvent, OnDrop);

        // Not before: the request may need to ask something, and a dialog needs its window.
        Opened += (_, _) => Start(request);

        // Commands and event handlers end up here when they throw: show it instead of ending the process.
        Dispatcher.UIThread.UnhandledException += OnUnhandled;
        Closed += (_, _) => Dispatcher.UIThread.UnhandledException -= OnUnhandled;
    }

    private async void Start(StartRequest request) => await ViewModel.StartAsync(request);

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        ViewModel.ReportError(e.Exception.Message);
        e.Handled = true;
    }

    public MainViewModel ViewModel => (MainViewModel)DataContext!;

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (!ViewModel.IsBusy)
            return;

        // Ending the process now would leave the temporaries behind.
        e.Cancel = true;
        await ViewModel.CancelAndWaitAsync();
        Close();
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        Classes.Set("dropping", false);
        var paths = (e.DataTransfer.TryGetFiles() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        await ViewModel.OpenPathsAsync(paths);
    }
}
