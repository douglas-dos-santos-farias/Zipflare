using Turbozip.Gui.Services;

namespace Turbozip.Gui.Tests;

internal sealed class FakeDialogs : IDialogs
{
    public IReadOnlyList<string> Files { get; set; } = [];
    public string? Picked { get; set; }
    public bool Confirmation { get; set; }
    public Queue<string?> Passwords { get; } = new();
    public List<string> Questions { get; } = [];
    public List<bool> Wrong { get; } = [];

    public Task<IReadOnlyList<string>> PickFilesAsync() => Task.FromResult(Files);

    public Task<IReadOnlyList<string>> PickFoldersAsync() => Task.FromResult(Files);

    public Task<string?> PickArchiveAsync() => Task.FromResult(Picked);

    public Task<string?> PickOutputAsync(string suggested) => Task.FromResult(Picked);

    public Task<string?> PickDestinationAsync() => Task.FromResult(Picked);

    public Task<string?> AskPasswordAsync(string archiveName, bool wrong)
    {
        Wrong.Add(wrong);
        return Task.FromResult(Passwords.Count > 0 ? Passwords.Dequeue() : null);
    }

    public Task<bool> ConfirmAsync(string question)
    {
        Questions.Add(question);
        return Task.FromResult(Confirmation);
    }
}
