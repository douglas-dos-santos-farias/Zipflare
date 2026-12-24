using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Turbozip.Client;

/// <summary>The arguments of each command. Paths go in full, so that none reads as an option.</summary>
internal static class CommandLine
{
    // Windows refuses a command line above 32767 characters, the executable's own path included.
    private const int WindowsLimit = 32_000;

    public static string[] Compress(IEnumerable<string> inputs, string output, CompressOptions options)
    {
        var paths = inputs.Select(Path.GetFullPath).ToList();
        if (paths.Count == 0)
            throw new ArgumentException("There is nothing to compress.", nameof(inputs));
        CheckPassword(options.Password);

        var args = new List<string> { "compress" };
        args.AddRange(paths);
        args.Add("-o");
        args.Add(Path.GetFullPath(output));
        Add(args, "--level", options.Level);
        Add(args, "--threads", options.Threads);
        Add(args, "--block-size", options.BlockSize);
        Add(args, "--volume-size", options.VolumeSize);
        if (options.Password is not null)
            args.Add("--encrypt");
        Add(args, options.ExistingFiles);
        return Protocol(args);
    }

    public static string[] Extract(string archive, string destination, ExtractOptions options)
    {
        CheckPassword(options.Password);

        var args = new List<string> { "extract", Path.GetFullPath(archive), "-d", Path.GetFullPath(destination) };
        Add(args, "--threads", options.Threads);
        if (options.Include is { } include)
        {
            // The command line takes no names for "everything": the opposite of an empty selection.
            if (include.Count == 0)
                throw new ArgumentException("The selection is empty; leave it null to extract everything.", nameof(options));

            args.Add("--include");
            args.AddRange(include.Select(name => name.StartsWith("-", StringComparison.Ordinal) ? "./" + name : name));
        }

        Add(args, options.ExistingFiles);
        return Protocol(args);
    }

    public static string[] Test(string archive, string? password)
    {
        CheckPassword(password);
        return Protocol(["test", Path.GetFullPath(archive)]);
    }

    public static string[] List(string archive) => ["list", Path.GetFullPath(archive), "--json"];

    /// <summary>One command line, quoted as CommandLineToArgvW reads it; .NET on Linux reads it the same way.</summary>
    public static string Join(IReadOnlyList<string> args, bool windows)
    {
        var line = new StringBuilder();
        foreach (var arg in args)
        {
            if (line.Length > 0)
                line.Append(' ');
            Quote(line, arg);
        }

        return windows && line.Length > WindowsLimit
            ? throw new ArgumentException(
                $"Too many or too long names for one Windows command line ({WindowsLimit} characters): pass the folder that holds them.",
                nameof(args))
            : line.ToString();
    }

    private static void Quote(StringBuilder line, string arg)
    {
        if (arg.Length > 0 && arg.IndexOfAny([' ', '\t', '\n', '\v', '"']) < 0)
        {
            line.Append(arg);
            return;
        }

        // Backslashes are literal except before a quote, where each must be doubled.
        line.Append('"');
        var backslashes = 0;
        foreach (var c in arg)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }

            line.Append('\\', c == '"' ? (backslashes * 2) + 1 : backslashes).Append(c);
            backslashes = 0;
        }

        line.Append('\\', backslashes * 2).Append('"');
    }

    // The password is the first line of stdin: empty would mean none, and a line break would cut it.
    private static void CheckPassword(string? password)
    {
        if (password is not null && (password.Length == 0 || password.IndexOfAny(['\r', '\n']) >= 0))
            throw new ArgumentException("A password cannot be empty or contain line breaks; use null for none.", nameof(password));
    }

    private static void Add(List<string> args, string option, long? value)
    {
        if (value is not { } number)
            return;

        args.Add(option);
        args.Add(number.ToString(CultureInfo.InvariantCulture));
    }

    private static void Add(List<string> args, ExistingFiles existing)
    {
        if (existing == ExistingFiles.Overwrite)
            args.Add("--overwrite");
        else if (existing == ExistingFiles.Skip)
            args.Add("--skip-existing");
    }

    private static string[] Protocol(List<string> args)
    {
        args.Add("--json");
        args.Add("--password-stdin");
        return [.. args];
    }
}
