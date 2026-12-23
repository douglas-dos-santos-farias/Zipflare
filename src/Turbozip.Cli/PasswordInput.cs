using System.Text;

namespace Turbozip.Cli;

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
                using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
                first.SetResult(input.ReadLine());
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

    /// <summary>Asks at the terminal without echo; null when there is no terminal or nothing is typed.</summary>
    public static string? Prompt(string label)
    {
        if (Console.IsInputRedirected)
            return null;

        Console.Error.Write(label);
        var password = new StringBuilder();

        // ReadKey would not return on Ctrl+C: it is taken as a key while asking.
        Console.TreatControlCAsInput = true;
        try
        {
            while (Console.ReadKey(intercept: true) is var key && key.Key != ConsoleKey.Enter)
            {
                if (key.Key == ConsoleKey.C && key.Modifiers.HasFlag(ConsoleModifiers.Control))
                    throw new OperationCanceledException();

                if (key.Key == ConsoleKey.Backspace)
                    password.Length = Math.Max(0, password.Length - 1);
                else if (!char.IsControl(key.KeyChar))
                    password.Append(key.KeyChar);
            }
        }
        finally
        {
            Console.TreatControlCAsInput = false;
            Console.Error.WriteLine();
        }

        return password.Length > 0 ? password.ToString() : null;
    }
}
