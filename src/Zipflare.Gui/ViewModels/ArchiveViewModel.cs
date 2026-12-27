using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Zipflare.Application.UseCases;
using Zipflare.Domain;
using Zipflare.Gui.Services;

namespace Zipflare.Gui.ViewModels;

public sealed record EntryRow(ArchiveEntry Entry)
{
    public string Name => Entry.Name;

    public string Size => Entry.IsDirectory ? "" : Format.Size(Entry.Size);

    public string Packed => Entry.IsDirectory ? "" : Format.Size(Entry.CompressedSize);

    public string Modified => Entry.Modified.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    public bool IsFolder => Entry.IsDirectory;

    /// <summary>What was left of the original size, 0 to 1.</summary>
    public double PackedFraction => Entry.Size > 0 ? Math.Clamp((double)Entry.CompressedSize / Entry.Size, 0, 1) : 0;

    public bool HasContent => Entry.Size > 0;

    public bool IsEncrypted => Entry.Encryption != EntryEncryption.None;
}

public sealed partial class ArchiveViewModel : ObservableObject
{
    private readonly string _path;
    private readonly Engine _engine;
    private readonly IDialogs _dialogs;
    private readonly Action<OperationViewModel> _show;

    private ArchiveViewModel(
        string path, IReadOnlyList<ArchiveEntry> entries, Engine engine, IDialogs dialogs, Action<OperationViewModel> show)
    {
        _path = path;
        _engine = engine;
        _dialogs = dialogs;
        _show = show;

        var file = Path.GetFileName(path);
        Name = file.EndsWith(".001", StringComparison.Ordinal) ? file[..^4] : file;
        // Without ".zip" to take off, the name alone would be the archive itself.
        var folder = Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? Name[..^4] : Name + "-extracted";
        Destination = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, folder);

        Entries = [.. entries.Select(e => new EntryRow(e))];
        // Sizes come from the archive: saturate instead of overflowing.
        var total = entries.Aggregate(0L, (sum, e) => sum > long.MaxValue - e.Size ? long.MaxValue : sum + e.Size);
        Summary = $"{entries.Count} {(entries.Count == 1 ? "entry" : "entries")}, {Format.Size(total)}"
            + (Entries.Any(e => e.IsEncrypted) ? ", password protected" : "");

        Selected.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(SelectedLabel));
            ExtractSelectedCommand.NotifyCanExecuteChanged();
        };
    }

    public static async Task<ArchiveViewModel> OpenAsync(
        string path, Engine engine, IDialogs dialogs, Action<OperationViewModel> show)
    {
        var entries = await Task.Run(() => engine.List.Execute(path));
        return new ArchiveViewModel(path, entries, engine, dialogs, show);
    }

    public string Name { get; }

    public string Summary { get; }

    public IReadOnlyList<EntryRow> Entries { get; }

    public ObservableCollection<EntryRow> Selected { get; } = [];

    public string SelectedLabel => Selected.Count > 0 ? $"Extract {Selected.Count} selected" : "Extract selected";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExtractAllCommand), nameof(ExtractSelectedCommand))]
    public partial string Destination { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExtractAllCommand), nameof(ExtractSelectedCommand))]
    private partial bool IsPreparing { get; set; }

    [ObservableProperty]
    public partial int OverwriteIndex { get; set; }

    [ObservableProperty]
    public partial int ThreadsIndex { get; set; }

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    private bool CanExtractAll => !IsPreparing && !string.IsNullOrWhiteSpace(Destination);

    private bool CanExtractSelected => CanExtractAll && Selected.Count > 0;

    [RelayCommand]
    private async Task Browse()
    {
        if (await _dialogs.PickDestinationAsync() is { } picked)
            Destination = picked;
    }

    [RelayCommand(CanExecute = nameof(CanExtractAll))]
    private Task ExtractAll() => ExtractAsync(null);

    [RelayCommand(CanExecute = nameof(CanExtractSelected))]
    private Task ExtractSelected() => ExtractAsync([.. Selected.Select(e => e.Name)]);

    private async Task ExtractAsync(string[]? only)
    {
        ErrorMessage = null;
        IsPreparing = true;
        try
        {
            await PrepareAsync(only);
        }
        finally
        {
            IsPreparing = false;
        }
    }

    private async Task PrepareAsync(string[]? only)
    {
        string? password = null;
        if (FirstEncrypted(only) is var encrypted and >= 0)
        {
            password = await AskPasswordAsync(encrypted);
            if (password is null)
                return;
        }

        var request = new ExtractRequest(
            _path, Destination.Trim(), password, (OverwritePolicy)OverwriteIndex,
            ThreadChoices.Value(ThreadsIndex), only);
        _show(new OperationViewModel(
            $"Extracting {Name}",
            $"Extracted {Name}",
            (progress, warn, ct) => _engine.Extract.ExecuteAsync(request, progress, warn, ct)));
    }

    /// <summary>
    /// The position of the first entry to extract that needs a password, or -1; a folder brings its content.
    /// </summary>
    private int FirstEncrypted(string[]? only)
    {
        var wanted = only?.Select(n => n.TrimEnd('/')).ToHashSet(StringComparer.Ordinal);
        bool Wanted(string name)
        {
            if (wanted is null)
                return true;

            name = name.TrimEnd('/');
            for (var end = name.Length; end > 0; end = name.LastIndexOf('/', end - 1))
            {
                if (wanted.Contains(name[..end]))
                    return true;
            }

            return false;
        }

        for (var i = 0; i < Entries.Count; i++)
        {
            var e = Entries[i].Entry;
            if (!e.IsDirectory && e.Encryption != EntryEncryption.None && e.HasSupportedEncryption && Wanted(e.Name))
                return i;
        }

        return -1;
    }

    /// <summary>Asks until the password opens the entry. Null when the user gives up or the archive cannot be read.</summary>
    private async Task<string?> AskPasswordAsync(int encrypted)
    {
        for (var wrong = false; ; wrong = true)
        {
            var password = await _dialogs.AskPasswordAsync(Name, wrong);
            if (password is null)
                return null;

            try
            {
                await Task.Run(async () =>
                {
                    await using var reader = _engine.Readers.Open(_path, password);
                    // A reader only opens the entries it listed itself.
                    reader.OpenEntry(reader.Entries[encrypted]).Dispose();
                });
                return password;
            }
            catch (ZipflareException e) when (e.Code == ErrorCode.WrongPassword)
            {
            }
            catch (Exception e) when (e is ZipflareException or IOException or UnauthorizedAccessException)
            {
                ErrorMessage = e.Message;
                return null;
            }
        }
    }
}
