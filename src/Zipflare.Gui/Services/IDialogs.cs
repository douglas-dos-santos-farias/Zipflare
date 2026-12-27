namespace Zipflare.Gui.Services;

/// <summary>What the view models need a window for. A null or empty answer means the user gave up.</summary>
public interface IDialogs
{
    Task<IReadOnlyList<string>> PickFilesAsync();

    Task<IReadOnlyList<string>> PickFoldersAsync();

    Task<string?> PickArchiveAsync();

    Task<string?> PickOutputAsync(string suggested);

    Task<string?> PickDestinationAsync();

    Task<string?> AskPasswordAsync(string archiveName, bool wrong);

    Task<bool> ConfirmAsync(string question);
}
