using System.Text;

namespace Zipflare.Cli;

internal static class PasswordInput
{
    /// <summary>
    /// The <c>--password-stdin</c> protocol: the first line is the password (empty for none), then a line
    /// <c>cancel</c> cancels. The thread is a background one: blocked in a read, it does not keep the process alive.
    /// </summary>
    public static async Task<string?> FromStdinAsync(CancellationTokenSource cancel)
    {
        var first = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() =>
        {
            try
            {
                // Detecting the encoding would let a byte order mark switch it: .NET Framework can send a UTF-16
                // one ahead of UTF-8 bytes. Whatever the mark, it decodes to these, and is dropped.
                using var input = new StreamReader(
                    Console.OpenStandardInput(), Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
                first.SetResult(input.ReadLine()?.TrimStart('\uFEFF', '\uFFFD', '\0'));
                while (input.ReadLine() is { } line)
                {
                    if (line == "cancel")
                        cancel.Cancel();
                }
            }
            catch (IOException e)
            {
                first.TrySetException(e);
            }
        })
        { IsBackground = true }.Start();

        var password = await first.Task.WaitAsync(cancel.Token).ConfigureAwait(false);
        return password is "" ? null : password;
    }

    /// <summary>While asking there is nothing to clean up, and the read cannot be cancelled: signals must end the process.</summary>
    public static bool Prompting => _prompting;

    private static volatile bool _prompting;

    /// <summary>Asks at the terminal without echo; null when there is no terminal or nothing is typed.</summary>
    public static string? Prompt(string label)
    {
        if (Console.IsInputRedirected)
            return null;

        Console.Error.Write(label);

        // ReadKey would not return on Ctrl+C: it is taken as a key while asking.
        Console.TreatControlCAsInput = true;
        _prompting = true;
        try
        {
            return Read(() => Console.ReadKey(intercept: true));
        }
        finally
        {
            _prompting = false;
            Console.TreatControlCAsInput = false;
            Console.Error.WriteLine();
        }
    }

    internal static string? Read(Func<ConsoleKeyInfo> readKey)
    {
        var password = new StringBuilder();
        while (readKey() is var key && key.Key != ConsoleKey.Enter)
        {
            if (key.Key == ConsoleKey.C && key.Modifiers.HasFlag(ConsoleModifiers.Control))
                throw new OperationCanceledException();

            // Unix, at the end of input (the terminal hung up): no key, a control character, at once and for ever.
            if (key.Key == default && char.IsControl(key.KeyChar))
                throw new OperationCanceledException();

            if (key.Key == ConsoleKey.Backspace)
                password.Length = Math.Max(0, password.Length - 1);
            else if (!char.IsControl(key.KeyChar))
                password.Append(key.KeyChar);
        }

        return password.Length > 0 ? password.ToString() : null;
    }
}
