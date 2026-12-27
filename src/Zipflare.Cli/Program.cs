using System.CommandLine;
using System.CommandLine.Invocation;
using System.CommandLine.Parsing;
using System.Globalization;
using System.Runtime.InteropServices;
using Zipflare.Application.UseCases;
using Zipflare.Cli;
using Zipflare.Domain;
using Zipflare.Infrastructure.Deflate;
using Zipflare.Infrastructure.FileSystem;
using Zipflare.Infrastructure.Zip;

const string PasswordStdin = "--password-stdin";

var json = args.Contains("--json");

// Before parsing: the parser's messages quote what it does not understand, which here may be a password.
if (args.Any(a => a != PasswordStdin
    && (a.StartsWith("-p", StringComparison.OrdinalIgnoreCase)
        || a.StartsWith("--pass", StringComparison.OrdinalIgnoreCase)
        || a.StartsWith("--pwd", StringComparison.OrdinalIgnoreCase))))
{
    new Reporter(json).Error(
        ErrorCode.Usage, $"A password is never taken from the command line: use {PasswordStdin}, or type it when asked.");
    return ExitCodeOf(ErrorCode.Usage);
}

var files = new LocalFileSystem();
var codec = new DeflateBlockCodec();
var readers = new ZipArchiveReaderFactory();

var jsonOption = new Option<bool>("--json") { Description = "Write one JSON object per line to stdout." };
var stdinOption = new Option<bool>(PasswordStdin)
{
    Description = "Read the password from the first line of stdin (empty for none); a later line 'cancel' cancels.",
};
var overwriteOption = new Option<bool>("--overwrite") { Description = "Replace existing files." };
var skipOption = new Option<bool>("--skip-existing") { Description = "Keep existing files and go on." };
var threadsOption = new Option<int?>("--threads") { Description = "Threads to use. Default: one per core." };

var inputsArgument = new Argument<string[]>("inputs") { Arity = ArgumentArity.OneOrMore, Description = "Files and folders." };
var outputOption = new Option<string>("--output", "-o") { Required = true, Description = "The archive to create." };
var levelOption = new Option<int>("--level") { DefaultValueFactory = _ => 6, Description = "0 (store) to 9." };
var blockOption = new Option<string>("--block-size") { Description = "64k to 16m. Default: 1m." };
var volumeOption = new Option<string>("--volume-size") { Description = "Split into name.zip.001... of this size, such as 100m." };
var encryptOption = new Option<bool>("--encrypt") { Description = "Protect with a password (AES-256). File names stay visible." };

var compress = new Command("compress", "Create a ZIP archive.")
{
    inputsArgument, outputOption, levelOption, threadsOption, blockOption, volumeOption, encryptOption,
    overwriteOption, skipOption, jsonOption, stdinOption,
};
compress.SetAction((parse, _) => RunAsync(parse, async (reporter, password, ct) =>
{
    var inputs = parse.GetValue(inputsArgument)!;
    RefuseOptions(inputs);

    var encrypt = parse.GetValue(encryptOption);
    var settings = new CompressionSettings(
        parse.GetValue(levelOption),
        parse.GetValue(threadsOption),
        parse.GetValue(blockOption) is { } block ? (int)Math.Min(ParseSize(block), int.MaxValue) : 1 << 20,
        parse.GetValue(volumeOption) is { } volume ? ParseSize(volume) : null);

    // Going on would write in the clear what the caller meant to protect.
    if (!encrypt && password is not null)
        throw Usage("A password was given without --encrypt.");

    if (encrypt && !parse.GetValue(stdinOption))
    {
        password = PasswordInput.Prompt("Password: ");
        if (password != PasswordInput.Prompt("Repeat the password: "))
            throw Usage("The passwords do not match.");
    }

    if (encrypt && password is null)
        throw Usage($"--encrypt needs a password: type it when asked or use {PasswordStdin}.");

    await new CompressArchive(files, codec, new ZipArchiveWriterFactory(files)).ExecuteAsync(
        new CompressRequest(inputs, parse.GetValue(outputOption)!, settings, password, Policy(parse)),
        reporter, reporter.Warning, ct);
}));

var archiveArgument = new Argument<string>("zip") { Description = "The archive; of a split one, its .001 file." };
var destinationOption = new Option<string>("--destination", "-d") { Required = true, Description = "The folder to extract into." };
var includeOption = new Option<string[]>("--include")
{
    AllowMultipleArgumentsPerToken = true,
    Description = "Extract only these entries or folders.",
};

var extract = new Command("extract", "Extract an archive.")
{
    archiveArgument, destinationOption, threadsOption, includeOption, overwriteOption, skipOption, jsonOption, stdinOption,
};
extract.SetAction((parse, _) => RunAsync(parse, async (reporter, password, ct) =>
{
    var archive = parse.GetValue(archiveArgument)!;
    var include = parse.GetValue(includeOption);
    RefuseOptions([archive, .. include ?? []]);
    await new ExtractArchive(files, codec, readers).ExecuteAsync(
        new ExtractRequest(
            archive,
            parse.GetValue(destinationOption)!,
            parse.GetValue(stdinOption) ? password : AskIfEncrypted(archive),
            Policy(parse),
            parse.GetValue(threadsOption),
            include is { Length: > 0 } ? include : null),
        reporter, reporter.Warning, ct);
}));

var test = new Command("test", "Check every entry of an archive.") { archiveArgument, jsonOption, stdinOption };
test.SetAction((parse, _) => RunAsync(parse, async (reporter, password, ct) =>
{
    var archive = parse.GetValue(archiveArgument)!;
    RefuseOptions([archive]);
    await new TestArchive(files, codec, readers).ExecuteAsync(
        archive, parse.GetValue(stdinOption) ? password : AskIfEncrypted(archive), null, reporter, ct);
}));

var list = new Command("list", "List the entries of an archive.") { archiveArgument, jsonOption };
list.SetAction((parse, _) => RunAsync(parse, (reporter, _, ct) =>
{
    var archive = parse.GetValue(archiveArgument)!;
    RefuseOptions([archive]);
    var entries = new ListArchive(readers).Execute(archive);
    reporter.Start(entries.Aggregate(0L, (sum, e) => sum > long.MaxValue - e.Size ? long.MaxValue : sum + e.Size));
    foreach (var entry in entries)
    {
        ct.ThrowIfCancellationRequested();
        reporter.Entry(entry);
    }

    return Task.CompletedTask;
}));

var root = new RootCommand("Parallel ZIP tool.") { compress, extract, test, list };

// Without response files, so that a file named "@something" is just a file.
var result = root.Parse(args, new ParserConfiguration { ResponseFileTokenReplacer = null });
if (result.Action is ParseErrorAction)
{
    // The parser quotes what it could not use, which may be a password typed with the wrong option:
    // neither unmatched tokens nor bad values are repeated.
    var message = result.UnmatchedTokens.Count > 0
        ? "Unrecognized argument."
        : string.Join(" ", result.Errors.Select(e => e.SymbolResult is OptionResult { Tokens.Count: > 0 } option
            ? $"Invalid value for {option.Option.Name}."
            : e.Message));
    new Reporter(json).Error(ErrorCode.Usage, message);
    return ExitCodeOf(ErrorCode.Usage);
}

return await result.InvokeAsync(new InvocationConfiguration
{
    // Ctrl+C and errors are handled by RunAsync; the library's handling would end the process over our temporaries.
    ProcessTerminationTimeout = null,
    EnableDefaultExceptionHandler = false,
    // Help and the like are not JSON.
    Output = json ? Console.Error : Console.Out,
});

async Task<int> RunAsync(ParseResult parse, Func<Reporter, string?, CancellationToken, Task> operation)
{
    var reporter = new Reporter(parse.GetValue(jsonOption));

    // Never disposed: the stdin thread may still cancel it on the way out.
    var cancel = new CancellationTokenSource();
    // Never disposed either: a handler may be waiting on it.
    var finished = new ManualResetEventSlim();
    void Cancel(PosixSignalContext context)
    {
        // Left to its default action, which ends the process: nothing has been written yet.
        if (PasswordInput.Prompting)
            return;

        context.Cancel = true;
        cancel.Cancel();

        // Windows ends the process when the handler of a console close or shutdown returns, whatever Cancel says.
        if (OperatingSystem.IsWindows() && context.Signal is PosixSignal.SIGHUP or PosixSignal.SIGTERM)
            finished.Wait(TimeSpan.FromSeconds(5));
    }

    using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Cancel);
    using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Cancel);
    using var hangUp = PosixSignalRegistration.Create(PosixSignal.SIGHUP, Cancel);
    using var quit = PosixSignalRegistration.Create(PosixSignal.SIGQUIT, Cancel);
    try
    {
        if (parse.GetValue(overwriteOption) && parse.GetValue(skipOption))
            throw Usage("--overwrite and --skip-existing exclude each other.");

        var password = parse.GetValue(stdinOption) ? await PasswordInput.FromStdinAsync(cancel) : null;
        await operation(reporter, password, cancel.Token);
        reporter.Done();
        return 0;
    }
    catch (ZipflareException e)
    {
        reporter.Error(e.Code, e.Message);
        return ExitCodeOf(e.Code);
    }
    catch (OperationCanceledException)
    {
        reporter.Error(ErrorCode.Cancelled, "Cancelled.");
        return ExitCodeOf(ErrorCode.Cancelled);
    }
    catch (Exception e)
    {
        reporter.Error(ErrorCode.Failure, e.Message);
        return ExitCodeOf(ErrorCode.Failure);
    }
    finally
    {
        finished.Set();
    }
}

// An unknown option is taken for a value, and errors name the value: it may carry a password.
static void RefuseOptions(IEnumerable<string> values)
{
    if (values.Any(v => v.StartsWith('-')))
        throw Usage("Unrecognized argument.");
}

OverwritePolicy Policy(ParseResult parse) =>
    parse.GetValue(overwriteOption) ? OverwritePolicy.Overwrite
    : parse.GetValue(skipOption) ? OverwritePolicy.Skip
    : OverwritePolicy.Fail;

string? AskIfEncrypted(string archive) =>
    !Console.IsInputRedirected
    && new ListArchive(readers).Execute(archive).Any(e => e.Encryption != EntryEncryption.None && e.HasSupportedEncryption)
        ? PasswordInput.Prompt("Password: ")
        : null;

// Bytes, or with a binary suffix: 64k, 1m, 4g.
static long ParseSize(string text)
{
    var shift = text.Length == 0 ? 0 : char.ToLowerInvariant(text[^1]) switch { 'k' => 10, 'm' => 20, 'g' => 30, _ => 0 };
    return long.TryParse(shift == 0 ? text : text[..^1], NumberStyles.None, CultureInfo.InvariantCulture, out var number)
        && number <= long.MaxValue >> shift
            ? number << shift
            : throw Usage("Not a size. Use bytes or a k, m or g suffix.");
}

static ZipflareException Usage(string message) => new(ErrorCode.Usage, message);

static int ExitCodeOf(ErrorCode code) => code switch
{
    ErrorCode.Usage => 2,
    ErrorCode.WrongPassword => 3,
    ErrorCode.CorruptArchive => 4,
    ErrorCode.Cancelled => 5,
    _ => 1,
};
