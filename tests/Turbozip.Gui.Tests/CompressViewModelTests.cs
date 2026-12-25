using Turbozip.Domain;
using Turbozip.Gui.ViewModels;

namespace Turbozip.Gui.Tests;

public sealed class CompressViewModelTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly Engine _engine = Engine.Create();
    private OperationViewModel? _shown;

    public void Dispose() => _dir.Dispose();

    private CompressViewModel New() => new(_engine, _dialogs, operation => _shown = operation);

    private async Task<OperationViewModel> CompressAsync(CompressViewModel viewModel)
    {
        await viewModel.CompressCommand.ExecuteAsync(null);
        var operation = Assert.IsType<OperationViewModel>(_shown);
        await operation.RunAsync();
        return operation;
    }

    [Fact]
    public async Task Compress_CreatesArchiveWithDefaults()
    {
        var viewModel = New();
        viewModel.AddPaths([_dir.File("a.db", TempDir.Random(100 * 1024))]);

        var operation = await CompressAsync(viewModel);

        Assert.Equal(OperationState.Succeeded, operation.State);
        Assert.Equal("Compressed a.zip", operation.Title);
        Assert.Equal("a.db", Assert.Single(_engine.List.Execute(_dir.At("a.zip"))).Name);
        Assert.Equal((6, 0), (viewModel.Level, viewModel.VolumeIndex));
    }

    [Fact]
    public void FirstInput_SuggestsOutput()
    {
        var viewModel = New();
        Directory.CreateDirectory(_dir.At("my.photos"));

        viewModel.AddPaths([_dir.At("my.photos")]);
        viewModel.AddPaths([_dir.File("b.txt", [1])]);

        Assert.Equal(_dir.At("my.photos.zip"), viewModel.Output);
        Assert.Equal(["folder", "1 B"], viewModel.Inputs.Select(i => i.SizeText));
    }

    [Fact]
    public void AddPaths_IgnoresDuplicates()
    {
        var viewModel = New();
        var file = _dir.File("a.txt", [1]);

        viewModel.AddPaths([file, file]);
        viewModel.AddPaths([file]);

        Assert.Single(viewModel.Inputs);
    }

    [Fact]
    public void Compress_Disabled_WithoutInputsOrOutput()
    {
        var viewModel = New();
        Assert.False(viewModel.CompressCommand.CanExecute(null));

        viewModel.AddPaths([_dir.File("a.txt", [1])]);
        Assert.True(viewModel.CompressCommand.CanExecute(null));

        viewModel.Output = "  ";
        Assert.False(viewModel.CompressCommand.CanExecute(null));
    }

    [Fact]
    public async Task PasswordMismatch_ShowsError_AndDoesNotStart()
    {
        var viewModel = New();
        viewModel.AddPaths([_dir.File("a.txt", [1])]);
        viewModel.Password = "secret";
        viewModel.Repeat = "secreT";

        await viewModel.CompressCommand.ExecuteAsync(null);

        Assert.Equal("The passwords do not match.", viewModel.ErrorMessage);
        Assert.Null(_shown);
    }

    [Fact]
    public async Task Password_EncryptsEntries()
    {
        var viewModel = New();
        viewModel.AddPaths([_dir.File("a.txt", [1, 2, 3])]);
        viewModel.Password = viewModel.Repeat = "secret";

        var operation = await CompressAsync(viewModel);
        operation.CloseCommand.Execute(null);

        Assert.Equal(EntryEncryption.Aes, Assert.Single(_engine.List.Execute(_dir.At("a.zip"))).Encryption);
        Assert.Equal(("", ""), (viewModel.Password, viewModel.Repeat));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExistingOutput_IsOnlyReplacedWhenConfirmed(bool confirmed)
    {
        var output = _dir.File("a.zip", "old"u8.ToArray());
        var viewModel = New();
        viewModel.AddPaths([_dir.File("a.txt", [1])]);
        _dialogs.Confirmation = confirmed;

        await viewModel.CompressCommand.ExecuteAsync(null);

        Assert.Equal("Replace a.zip?", Assert.Single(_dialogs.Questions));
        if (!confirmed)
        {
            Assert.Null(_shown);
            Assert.Equal("old"u8.ToArray(), File.ReadAllBytes(output));
            return;
        }

        await _shown!.RunAsync();
        Assert.Equal(OperationState.Succeeded, _shown.State);
        Assert.Single(_engine.List.Execute(output));
    }

    [Theory]
    [InlineData("a.zip.001")]
    [InlineData("a.zip.002")]
    public async Task ExistingVolume_AsksToo(string volume)
    {
        _dir.File(volume, "old"u8.ToArray());
        var viewModel = New();
        viewModel.AddPaths([_dir.File("a.txt", [1])]);
        viewModel.VolumeIndex = 1;

        await viewModel.CompressCommand.ExecuteAsync(null);

        Assert.Equal("Replace the volumes of a.zip?", Assert.Single(_dialogs.Questions));
        Assert.Null(_shown);
    }

    [Fact]
    public void Output_IsNeverAnInput()
    {
        var zip = _dir.File("fotos.zip", [1]);
        var viewModel = New();
        viewModel.AddPaths([zip]);
        Assert.Equal(_dir.At("fotos-archive.zip"), viewModel.Output);

        var other = New();
        other.AddPaths([_dir.File("a.txt", [1])]);
        other.AddPaths([_dir.File("a.zip", [1])]);
        Assert.Equal(_dir.At("a-archive.zip"), other.Output);
    }

    private CompressViewModel WithFolder()
    {
        _dir.File("p/b.txt", [1, 2]);
        _dir.File("p/sub/c.txt", [1]);
        var viewModel = New();
        viewModel.AddPaths([_dir.At("p")]);
        return viewModel;
    }

    private static IEnumerable<(string, int, string)> Shown(CompressViewModel viewModel) =>
        viewModel.Rows.Select(r => (r.Name, r.Depth, r.SizeText));

    [Fact]
    public void Folder_ShowsItsContentNested_FoldersFirst()
    {
        var viewModel = WithFolder();

        Assert.Equal([("p", 0, "folder"), ("sub", 1, "folder"), ("b.txt", 1, "2 B")], Shown(viewModel));
        Assert.Single(viewModel.Inputs); // what gets compressed is still the folder
    }

    [Fact]
    public void Subfolder_ExpandsAndCollapses()
    {
        var viewModel = WithFolder();
        var sub = viewModel.Rows[1];

        viewModel.ToggleCommand.Execute(sub);
        Assert.Equal(["sub", "c.txt", "b.txt"], viewModel.Rows.Skip(1).Select(r => r.Name));
        Assert.Equal(2, viewModel.Rows[2].Depth);

        viewModel.ToggleCommand.Execute(viewModel.Rows[0]);
        Assert.Single(viewModel.Rows);
        Assert.False(viewModel.Rows[0].IsExpanded);
    }

    [Fact]
    public void RemovingAFolder_TakesItsRows()
    {
        var viewModel = WithFolder();
        viewModel.AddPaths([_dir.File("z.txt", [1])]);

        viewModel.RemoveCommand.Execute(viewModel.Inputs[0]);
        Assert.Equal(["z.txt"], viewModel.Rows.Select(r => r.Name));

        viewModel.ClearCommand.Execute(null);
        Assert.Empty(viewModel.Rows);
    }

    [Fact]
    public void FolderGoneBeforeExpanding_ShowsAnError()
    {
        var viewModel = WithFolder();
        Directory.Delete(_dir.At("p/sub"), recursive: true);

        viewModel.ToggleCommand.Execute(viewModel.Rows[1]);

        Assert.False(string.IsNullOrEmpty(viewModel.ErrorMessage));
        Assert.False(viewModel.Rows[1].IsExpanded);
    }

    [Fact]
    public void Inputs_SayWhereTheyAre_ContentDoesNot()
    {
        var viewModel = WithFolder();

        Assert.Equal(Path.GetDirectoryName(_dir.At("p")), viewModel.Rows[0].Location);
        Assert.Null(viewModel.Rows[1].Location);
    }

    // The second box is hidden without a password: what it holds could not be seen, nor corrected.
    [Fact]
    public void ClearingThePassword_ClearsItsRepetition()
    {
        var viewModel = New();
        viewModel.Password = viewModel.Repeat = "secret";

        viewModel.Password = "";

        Assert.Equal("", viewModel.Repeat);
    }

    [Theory]
    [InlineData(0, "Store only")]
    [InlineData(1, "Fast")]
    [InlineData(6, "Balanced")]
    [InlineData(8, "Small")]
    [InlineData(9, "Smallest")]
    public void Level_HasAName(int level, string name)
    {
        var viewModel = New();

        viewModel.Level = level;

        Assert.Equal($"{level}, {name}", viewModel.LevelText);
    }

    // Not wherever the app happened to be started from.
    [Fact]
    public async Task ANameAlone_GoesNextToTheFirstInput()
    {
        var viewModel = New();
        viewModel.AddPaths([_dir.File("a.txt", [1])]);
        viewModel.Output = "b.zip";

        await viewModel.CompressCommand.ExecuteAsync(null);
        await _shown!.RunAsync();

        Assert.True(File.Exists(_dir.At("b.zip")));
    }

    [Fact]
    public void WithoutAName_ThereIsNothingToCompressTo()
    {
        var viewModel = New();
        viewModel.AddPaths([_dir.File("a.txt", [1])]);

        viewModel.Output = " ";

        Assert.False(viewModel.CompressCommand.CanExecute(null));
    }
}
