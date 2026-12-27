using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Zipflare.Gui.Views;

namespace Zipflare.Gui.Services;

public sealed class WindowDialogs(Window owner) : IDialogs
{
    public async Task<IReadOnlyList<string>> PickFilesAsync() =>
        LocalPaths(await owner.StorageProvider.OpenFilePickerAsync(new() { Title = "Add files", AllowMultiple = true }));

    public async Task<IReadOnlyList<string>> PickFoldersAsync() =>
        LocalPaths(await owner.StorageProvider.OpenFolderPickerAsync(new() { Title = "Add folder", AllowMultiple = true }));

    public async Task<string?> PickArchiveAsync() => LocalPaths(await owner.StorageProvider.OpenFilePickerAsync(new()
    {
        Title = "Open archive",
        FileTypeFilter = [new("ZIP archives") { Patterns = ["*.zip", "*.001"] }, FilePickerFileTypes.All],
    })).FirstOrDefault();

    public async Task<string?> PickOutputAsync(string suggested)
    {
        var folder = Path.GetDirectoryName(suggested);
        var file = await owner.StorageProvider.SaveFilePickerAsync(new()
        {
            Title = "Save as",
            SuggestedFileName = Path.GetFileName(suggested),
            SuggestedStartLocation = string.IsNullOrEmpty(folder)
                ? null
                : await owner.StorageProvider.TryGetFolderFromPathAsync(folder),
            DefaultExtension = "zip",
            // The view model asks before replacing anything, volumes included.
            ShowOverwritePrompt = false,
        });
        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickDestinationAsync() =>
        LocalPaths(await owner.StorageProvider.OpenFolderPickerAsync(new() { Title = "Extract to" })).FirstOrDefault();

    public Task<string?> AskPasswordAsync(string archiveName, bool wrong) => new PromptWindow(
        $"{archiveName} is password protected", "Extract", password: true, wrong ? "Wrong password. Try again." : null)
        .ShowDialog<string?>(owner);

    public async Task<bool> ConfirmAsync(string question) =>
        await new PromptWindow(question, "Replace", password: false).ShowDialog<string?>(owner) is not null;

    private static string[] LocalPaths(IEnumerable<IStorageItem> items) =>
        [.. items.Select(i => i.TryGetLocalPath()).OfType<string>()];
}
