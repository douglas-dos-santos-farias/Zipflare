using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbozip.Application.UseCases;
using Turbozip.Domain;
using Turbozip.Gui.Services;
using Turbozip.Infrastructure.Volumes;

namespace Turbozip.Gui.ViewModels;

/// <summary>A line of the inputs list: an input itself (depth 0) or something inside an input folder.</summary>
public sealed partial class InputRow(string path, string sizeText, int depth, bool isFolder) : ObservableObject
{
    public string Path { get; } = path;

    // A drive root has no name.
    public string Name { get; } = System.IO.Path.GetFileName(path) is { Length: > 0 } name ? name : path;

    /// <summary>The folder an input is in; what is inside an input is already shown under it.</summary>
    public string? Location { get; } = depth == 0 ? System.IO.Path.GetDirectoryName(path) : null;

    public string SizeText { get; } = sizeText;

    public int Depth { get; } = depth;

    public double Indent => Depth * 20;

    public bool IsFolder { get; } = isFolder;

    public bool IsInput => Depth == 0;

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }
}

public sealed partial class CompressViewModel : ObservableObject
{
    private readonly Engine _engine;
    private readonly IDialogs _dialogs;
    private readonly Action<OperationViewModel> _show;
    private string? _suggested;

    public CompressViewModel(Engine engine, IDialogs dialogs, Action<OperationViewModel> show)
    {
        _engine = engine;
        _dialogs = dialogs;
        _show = show;
        Inputs.CollectionChanged += (_, _) =>
        {
            CompressCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(Summary));
        };
    }

    public static IReadOnlyList<long?> VolumeSizes { get; } = [null, 100L << 20, 700L << 20, 4L << 30];

    /// <summary>What gets compressed.</summary>
    public ObservableCollection<InputRow> Inputs { get; } = [];

    /// <summary>What the list shows: the inputs, each followed by the open part of its content.</summary>
    public ObservableCollection<InputRow> Rows { get; } = [];

    public string Summary => Inputs.Count switch
    {
        0 => "Nothing added yet",
        1 => "1 item to compress",
        var count => $"{count} items to compress",
    };

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CompressCommand))]
    public partial string Output { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LevelText))]
    public partial int Level { get; set; } = 6;

    public string LevelText => $"{Level}, " + Level switch
    {
        0 => "Store only",
        <= 3 => "Fast",
        <= 6 => "Balanced",
        <= 8 => "Small",
        _ => "Smallest",
    };

    [ObservableProperty]
    public partial string Password { get; set; } = "";

    [ObservableProperty]
    public partial string Repeat { get; set; } = "";

    [ObservableProperty]
    public partial int VolumeIndex { get; set; }

    [ObservableProperty]
    public partial int ThreadsIndex { get; set; }

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    partial void OnPasswordChanged(string value)
    {
        // Its box is hidden without a password.
        if (value.Length == 0)
            Repeat = "";
    }

    public void AddPaths(IEnumerable<string> paths)
    {
        var comparer = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        foreach (var path in paths.Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p))))
        {
            var isFolder = Directory.Exists(path);
            var file = new FileInfo(path);
            if ((!isFolder && !file.Exists) || Inputs.Any(i => comparer.Equals(i.Path, path)))
                continue;

            if (Inputs.Count == 0 && Output.Length == 0)
                Output = _suggested = Suggest(path, isFolder);
            var input = new InputRow(path, isFolder ? "folder" : Format.Size(file.Length), 0, isFolder);
            Inputs.Add(input);
            Rows.Add(input);
            if (isFolder)
                Toggle(input);
        }

        // Compressing a .zip: the name suggested for the output is then an input. A name the user typed is left alone.
        while (Output == _suggested && Inputs.Any(i => comparer.Equals(i.Path, Output)))
            Output = _suggested = Output[..^".zip".Length] + "-archive.zip";
    }

    [RelayCommand]
    private async Task AddFiles() => AddPaths(await _dialogs.PickFilesAsync());

    [RelayCommand]
    private async Task AddFolders() => AddPaths(await _dialogs.PickFoldersAsync());

    [RelayCommand]
    private async Task BrowseOutput()
    {
        if (await _dialogs.PickOutputAsync(Output) is { } picked)
            Output = picked;
    }

    [RelayCommand]
    private void Toggle(InputRow folder)
    {
        var next = Rows.IndexOf(folder) + 1;
        if (folder.IsExpanded)
        {
            RemoveContent(folder);
            folder.IsExpanded = false;
            return;
        }

        // ponytail: one level, read on the UI thread and inserted row by row; move it off if huge folders stutter.
        try
        {
            foreach (var child in Content(folder))
                Rows.Insert(next++, child);
            folder.IsExpanded = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ErrorMessage = e.Message;
        }
    }

    [RelayCommand]
    private void Remove(InputRow input)
    {
        RemoveContent(input);
        Rows.Remove(input);
        Inputs.Remove(input);
    }

    [RelayCommand]
    private void Clear()
    {
        Rows.Clear();
        Inputs.Clear();
    }

    private void RemoveContent(InputRow folder)
    {
        var next = Rows.IndexOf(folder) + 1;
        while (next < Rows.Count && Rows[next].Depth > folder.Depth)
            Rows.RemoveAt(next);
    }

    /// <summary>Folders first, then files, hidden ones included since they are compressed too.</summary>
    private static List<InputRow> Content(InputRow folder) =>
    [
        .. new DirectoryInfo(folder.Path)
            .EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false })
            .OrderBy(i => i is not DirectoryInfo)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .Select(i => new InputRow(
                i.FullName,
                // The engine leaves links out: say so rather than offer to open them.
                i.LinkTarget is not null ? "link, skipped" : i is FileInfo file ? Format.Size(file.Length) : "folder",
                folder.Depth + 1,
                i is DirectoryInfo && i.LinkTarget is null)),
    ];

    private bool CanCompress => Inputs.Count > 0 && !string.IsNullOrWhiteSpace(Output);

    [RelayCommand(CanExecute = nameof(CanCompress))]
    private async Task Compress()
    {
        ErrorMessage = null;
        if (Password != Repeat)
        {
            ErrorMessage = "The passwords do not match.";
            return;
        }

        // A name alone goes next to the first input, not wherever the app was started from.
        var output = Path.GetFullPath(Output.Trim(), Path.GetDirectoryName(Inputs[0].Path) ?? Inputs[0].Path);
        var volumeSize = VolumeSizes[VolumeIndex];
        var name = Path.GetFileName(output);
        var policy = OverwritePolicy.Fail;
        if (volumeSize is null ? File.Exists(output) : VolumeOutputFile.Exists(output))
        {
            if (!await _dialogs.ConfirmAsync(volumeSize is null ? $"Replace {name}?" : $"Replace the volumes of {name}?"))
                return;
            policy = OverwritePolicy.Overwrite;
        }

        var request = new CompressRequest(
            [.. Inputs.Select(i => i.Path)],
            output,
            new CompressionSettings(Level, ThreadChoices.Value(ThreadsIndex), VolumeSize: volumeSize),
            Password.Length > 0 ? Password : null,
            policy);
        var operation = new OperationViewModel(
            $"Compressing {name}",
            $"Compressed {name}",
            (progress, warn, ct) => _engine.Compress.ExecuteAsync(request, progress, warn, ct));
        operation.Closed += () =>
        {
            if (operation.State == OperationState.Succeeded)
                Password = Repeat = "";
        };
        _show(operation);
    }

    private static string Suggest(string path, bool isFolder)
    {
        // A drive root has neither a parent nor a name.
        if (Path.GetDirectoryName(path) is not { } parent)
            return Path.Combine(path, "archive.zip");

        var name = isFolder ? Path.GetFileName(path) : Path.GetFileNameWithoutExtension(path);
        return Path.Combine(parent, (name.Length > 0 ? name : Path.GetFileName(path)) + ".zip");
    }
}
