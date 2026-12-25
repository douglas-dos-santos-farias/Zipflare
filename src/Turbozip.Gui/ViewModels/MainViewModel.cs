using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbozip.Domain;
using Turbozip.Gui.Services;

namespace Turbozip.Gui.ViewModels;

public sealed class StartPage;

/// <summary>One page at a time: start, compression, open archive or operation.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly Engine _engine;
    private readonly IDialogs _dialogs;
    private OperationViewModel? _running;

    public MainViewModel(Engine engine, IDialogs dialogs)
    {
        _engine = engine;
        _dialogs = dialogs;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    public partial object Page { get; private set; } = new StartPage();

    [ObservableProperty]
    public partial string? ErrorMessage { get; private set; }

    public string Title => Page is ArchiveViewModel archive ? $"{archive.Name} - TurboZip" : "TurboZip";

    public bool IsBusy => _running is { IsRunning: true };

    public void ReportError(string message) => ErrorMessage = message;

    /// <summary>The archive a dropped path stands for: a later volume means its set.</summary>
    public static string? ArchiveOf(string path)
    {
        var match = ArchiveName().Match(path);
        if (!match.Success || Directory.Exists(path))
            return null;

        return match.Groups["volume"] is { Success: true } volume ? path[..volume.Index] + ".001" : path;
    }

    public async Task OpenPathsAsync(IReadOnlyList<string> paths)
    {
        if (IsBusy || paths.Count == 0)
            return;

        if (Page is OperationViewModel)
            Go(new StartPage());

        if (Page is CompressViewModel compress)
            compress.AddPaths(paths);
        else if (paths.Count == 1 && ArchiveOf(paths[0]) is { } archive)
            await OpenAsync(archive);
        else
            Compress(paths);
    }

    public async Task CancelAndWaitAsync()
    {
        if (_running is { IsRunning: true } operation)
        {
            operation.Cancel();
            await operation.Completion;
        }
    }

    [RelayCommand]
    private async Task AddFiles() => Compress(await _dialogs.PickFilesAsync());

    [RelayCommand]
    private async Task AddFolder() => Compress(await _dialogs.PickFoldersAsync());

    [RelayCommand]
    private async Task OpenArchive()
    {
        if (await _dialogs.PickArchiveAsync() is { } path)
            await OpenAsync(ArchiveOf(path) ?? path);
    }

    [RelayCommand]
    private void Back() => Go(new StartPage());

    private void Go(object page)
    {
        ErrorMessage = null;
        Page = page;
    }

    private void Compress(IReadOnlyList<string> paths)
    {
        // A picker need not block the window: an operation may have started meanwhile.
        if (paths.Count == 0 || IsBusy)
            return;

        CompressViewModel compress = null!;
        compress = new CompressViewModel(_engine, _dialogs, operation => Show(compress, operation));
        compress.AddPaths(paths);
        Go(compress);
    }

    private async Task OpenAsync(string path)
    {
        ErrorMessage = null;
        var origin = Page;
        try
        {
            ArchiveViewModel archive = null!;
            archive = await ArchiveViewModel.OpenAsync(path, _engine, _dialogs, operation => Show(archive, operation));

            // Reading takes a while: if the user has moved on, this one is no longer wanted.
            if (Page == origin)
                Go(archive);
        }
        catch (Exception e) when (e is TurbozipException or IOException or UnauthorizedAccessException)
        {
            ErrorMessage = e.Message;
        }
    }

    /// <summary>Runs what a page asked for, unless the user has left that page while it was preparing.</summary>
    private void Show(object origin, OperationViewModel operation)
    {
        if (Page != origin || IsBusy)
            return;

        _running = operation;
        operation.Closed += () => Go(operation.State == OperationState.Succeeded ? new StartPage() : origin);
        Go(operation);

        // Never throws.
        _ = operation.RunAsync();
    }

    [GeneratedRegex(@"\.zip(?<volume>\.[0-9]{3,})?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArchiveName();
}
