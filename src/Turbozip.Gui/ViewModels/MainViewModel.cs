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
    private readonly IDefaultApp? _defaultApp;
    private OperationViewModel? _running;

    // The archive being read, until its page is there or the user has moved on.
    private object? _reading;

    public MainViewModel(Engine engine, IDialogs dialogs, IDefaultApp? defaultApp = null)
    {
        _engine = engine;
        _dialogs = dialogs;
        _defaultApp = defaultApp;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    public partial object Page { get; private set; } = new StartPage();

    [ObservableProperty]
    public partial string? ErrorMessage { get; private set; }

    /// <summary>What an action outside the pages did.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; }

    public bool CanMakeDefault => _defaultApp is { IsAvailable: true };

    /// <summary>What is being opened, when it takes long enough to be worth saying.</summary>
    [ObservableProperty]
    public partial string? Opening { get; private set; }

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

    /// <summary>Does what the window was opened for, with the same pages as by hand.</summary>
    public async Task StartAsync(StartRequest request)
    {
        if (request.Error is not null)
        {
            ErrorMessage = request.Error;
            return;
        }

        var paths = request.Paths.Where(Path.Exists).ToList();
        if (paths.Count > 0)
            await StartAsync(request, paths);

        // Last: a new page clears the message.
        if (request.Paths.FirstOrDefault(p => !Path.Exists(p)) is { } missing)
        {
            var others = request.Paths.Count - paths.Count - 1;
            ErrorMessage = others == 0 ? $"{missing} was not found." : $"{missing} and {others} more were not found.";
        }
    }

    private async Task StartAsync(StartRequest request, List<string> paths)
    {
        switch (request.Action)
        {
            case StartAction.Open:
                await OpenPathsAsync(paths);
                return;

            case StartAction.Add or StartAction.Compress:
                Compress(paths);
                if (request.Output is not null && Page is CompressViewModel compress)
                {
                    compress.Output = request.Output;
                    await compress.CompressCommand.ExecuteAsync(null);
                }

                return;
        }

        await OpenAsync(ArchiveOf(paths[0]) ?? paths[0]);
        if (Page is not ArchiveViewModel archive)
            return;

        if (request.Action == StartAction.ExtractHere)
        {
            archive.Destination = Path.GetDirectoryName(paths[0])!;
        }
        else if (request.Action == StartAction.Extract)
        {
            if (await _dialogs.PickDestinationAsync() is not { } picked)
                return;
            archive.Destination = picked;
        }

        await archive.ExtractAllCommand.ExecuteAsync(null);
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

    [RelayCommand(CanExecute = nameof(CanMakeDefault))]
    private async Task MakeDefault()
    {
        ErrorMessage = Notice = null;
        try
        {
            Notice = await _defaultApp!.MakeDefaultAsync();
        }
        catch (IOException e)
        {
            ErrorMessage = e.Message;
        }
    }

    [RelayCommand]
    private void Back() => Go(new StartPage());

    private void Go(object page)
    {
        ErrorMessage = Notice = null;
        StopReading();
        Page = page;
    }

    private void StopReading()
    {
        _reading = null;
        Opening = null;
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
        ErrorMessage = Notice = null;
        StopReading();
        var turn = _reading = new object();
        try
        {
            ArchiveViewModel archive = null!;
            var opened = ArchiveViewModel.OpenAsync(path, _engine, _dialogs, operation => Show(archive, operation));

            // Most archives open at once: saying so would only flicker.
            await Task.WhenAny(opened, Task.Delay(200));
            if (_reading == turn && !opened.IsCompleted)
                Opening = $"Opening {Path.GetFileName(path)}";
            archive = await opened;

            // If the user has moved on, or opened another, this one is no longer wanted.
            if (_reading == turn)
                Go(archive);
        }
        catch (Exception e) when (e is TurbozipException or IOException or UnauthorizedAccessException)
        {
            if (_reading != turn)
                return;

            StopReading();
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
