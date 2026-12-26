using Zipflare.Gui.Services;

namespace Zipflare.Gui.Tests;

internal sealed class FakeDialogs : IDialogs
{
    public IReadOnlyList<string> Files { get; set; } = [];
    public string? Picked { get; set; }
    public bool Confirmation { get; set; }
    public Queue<string?> Passwords { get; } = new();
    public List<string> Questions { get; } = [];
    public List<bool> Wrong { get; } = [];
    /// <summary>When set, the password prompt stays open until it completes.</summary>
    public TaskCompletionSource<string?>? Prompt { get; set; }

    public Task<IReadOnlyList<string>> PickFilesAsync() => Task.FromResult(Files);

    public Task<IReadOnlyList<string>> PickFoldersAsync() => Task.FromResult(Files);

    public Task<string?> PickArchiveAsync() => Task.FromResult(Picked);

    public Task<string?> PickOutputAsync(string suggested) => Task.FromResult(Picked);

    public Task<string?> PickDestinationAsync() => Task.FromResult(Picked);

    public Task<string?> AskPasswordAsync(string archiveName, bool wrong)
    {
        Wrong.Add(wrong);
        return Prompt?.Task ?? Task.FromResult(Passwords.Count > 0 ? Passwords.Dequeue() : null);
    }

    public Task<bool> ConfirmAsync(string question)
    {
        Questions.Add(question);
        return Task.FromResult(Confirmation);
    }
}
