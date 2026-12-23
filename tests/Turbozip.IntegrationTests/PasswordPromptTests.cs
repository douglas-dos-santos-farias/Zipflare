using Turbozip.Cli;

namespace Turbozip.IntegrationTests;

public class PasswordPromptTests
{
    private static Func<ConsoleKeyInfo> Keys(params ConsoleKeyInfo[] keys) => new Queue<ConsoleKeyInfo>(keys).Dequeue;

    private static ConsoleKeyInfo Key(char c, ConsoleKey key = default) => new(c, key, false, false, false);

    /// <summary>What Unix gives once the terminal is gone, over and over: it must not be waited past.</summary>
    [Theory]
    [InlineData('\0')]
    [InlineData('\u0004')]
    public void EndOfInput_Cancels(char end) =>
        Assert.Throws<OperationCanceledException>(() => PasswordInput.Read(Keys(Key('a', ConsoleKey.A), Key(end))));

    [Fact]
    public void TypedKeys_UpToEnter_AreThePassword() =>
        // Unix names no key for a letter outside ASCII.
        Assert.Equal("aé", PasswordInput.Read(Keys(
            Key('a', ConsoleKey.A), Key('é'), Key('x', ConsoleKey.X), Key('\b', ConsoleKey.Backspace), Key('\r', ConsoleKey.Enter))));
}
