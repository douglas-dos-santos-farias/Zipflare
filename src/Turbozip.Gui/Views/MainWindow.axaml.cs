using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Turbozip.Gui.Services;
using Turbozip.Gui.ViewModels;

namespace Turbozip.Gui.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel(Engine.Create(), new WindowDialogs(this));
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
            e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, OnDrop);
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
        var paths = (e.DataTransfer.TryGetFiles() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        await ViewModel.OpenPathsAsync(paths);
    }
}
