using Turbozip.Application.UseCases;
using Turbozip.Domain;
using Turbozip.Gui.ViewModels;

namespace Turbozip.Gui.Tests;

public class OperationViewModelTests
{
    private const long MiB = 1 << 20;

    private sealed class FakeTime : TimeProvider
    {
        private long _now;

        public override long TimestampFrequency => 1000;

        public override long GetTimestamp() => _now;

        public void Advance(int seconds) => _now += seconds * 1000;
    }

    private static OperationViewModel New(Operation operation, TimeProvider? time = null) =>
        new("Compressing x.zip", "Compressed x.zip", operation, time);

    [Fact]
    public async Task Refresh_ComputesSpeedAndTimeLeft()
    {
        var time = new FakeTime();
        var gate = new TaskCompletionSource();
        var reported = new TaskCompletionSource<IProgress<ProgressInfo>>();
        var viewModel = New((progress, _, _) =>
        {
            progress.Report(new ProgressInfo(0, 400 * MiB, ""));
            reported.SetResult(progress);
            return gate.Task;
        }, time);
        var run = viewModel.RunAsync();
        var progress = await reported.Task;

        viewModel.Refresh();
        Assert.Equal("Estimating…", viewModel.TimeLeft);

        time.Advance(2);
        progress.Report(new ProgressInfo(100 * MiB, 400 * MiB, "a.db"));
        viewModel.Refresh();

        Assert.Equal(
            ("25%", "100 MiB of 400 MiB", "50 MiB/s", "6 s", "a.db"),
            (viewModel.Percent, viewModel.Processed, viewModel.Speed, viewModel.TimeLeft, viewModel.CurrentEntry));
        gate.SetResult();
        await run;
    }

    [Fact]
    public async Task Success_SetsDoneTitleAndSummary()
    {
        var time = new FakeTime();
        var viewModel = New((progress, _, _) =>
        {
            progress.Report(new ProgressInfo(0, 400 * MiB, ""));
            time.Advance(8);
            progress.Report(new ProgressInfo(400 * MiB, 400 * MiB, "a.db"));
            return Task.CompletedTask;
        }, time);

        await viewModel.RunAsync();

        Assert.Equal(OperationState.Succeeded, viewModel.State);
        Assert.Equal("Compressed x.zip", viewModel.Title);
        Assert.Equal("100%", viewModel.Percent);
        Assert.Equal("400 MiB in 8 s, at 50 MiB/s on average.", viewModel.Summary);
        Assert.True(viewModel.Completion.IsCompleted);
    }

    [Fact]
    public async Task TurbozipException_ShowsItsMessage()
    {
        var viewModel = New((_, _, _) => throw new TurbozipException(ErrorCode.Failure, "No space."));

        await viewModel.RunAsync();

        Assert.Equal(
            (OperationState.Failed, "Operation failed", "No space."),
            (viewModel.State, viewModel.Title, viewModel.ErrorMessage));
    }

    [Fact]
    public async Task UnexpectedException_Fails_WithoutThrowing()
    {
        var viewModel = New((_, _, _) => throw new InvalidOperationException("boom"));

        await viewModel.RunAsync();

        Assert.Equal((OperationState.Failed, "boom"), (viewModel.State, viewModel.ErrorMessage));
    }

    [Fact]
    public async Task Cancel_EndsAsCancelled()
    {
        var viewModel = New((_, _, ct) => Task.Delay(Timeout.Infinite, ct));
        var run = viewModel.RunAsync();

        viewModel.Cancel();
        await run;

        Assert.Equal((OperationState.Cancelled, "Cancelled"), (viewModel.State, viewModel.Title));
    }

    [Fact]
    public async Task Warnings_ArriveOnRefresh()
    {
        var viewModel = New((_, warn, _) =>
        {
            warn("one");
            warn("two");
            return Task.CompletedTask;
        });

        await viewModel.RunAsync();

        Assert.Equal(["one", "two"], viewModel.Warnings);
    }

    [Fact]
    public async Task TotalZero_IsDoneAt100()
    {
        var viewModel = New((progress, _, _) =>
        {
            progress.Report(new ProgressInfo(0, 0, ""));
            return Task.CompletedTask;
        });

        await viewModel.RunAsync();

        Assert.Equal(("100%", 1d), (viewModel.Percent, viewModel.Fraction));
    }

    [Fact]
    public async Task Close_IsOnlyOfferedWhenOver()
    {
        var viewModel = New((_, _, ct) => Task.Delay(Timeout.Infinite, ct));
        var closed = 0;
        viewModel.Closed += () => closed++;
        var run = viewModel.RunAsync();
        Assert.False(viewModel.CloseCommand.CanExecute(null));

        viewModel.Cancel();
        await run;
        viewModel.CloseCommand.Execute(null);

        Assert.Equal(1, closed);
    }

    [Fact]
    public async Task Refresh_AfterTheEnd_ChangesNothing()
    {
        var viewModel = New((progress, _, _) =>
        {
            progress.Report(new ProgressInfo(0, 0, ""));
            return Task.CompletedTask;
        });
        await viewModel.RunAsync();

        viewModel.Refresh();

        Assert.Equal(("100%", 1d), (viewModel.Percent, viewModel.Fraction));
    }

    [Fact]
    public async Task HugeTimeLeft_DoesNotOverflow()
    {
        var time = new FakeTime();
        var viewModel = New((progress, _, _) =>
        {
            progress.Report(new ProgressInfo(0, 4L << 40, ""));
            time.Advance(2);
            progress.Report(new ProgressInfo(4, 4L << 40, ""));
            return Task.Delay(50);
        }, time);
        var run = viewModel.RunAsync();
        await Task.Delay(10, TestContext.Current.CancellationToken);

        viewModel.Refresh();

        Assert.Equal("Estimating…", viewModel.TimeLeft);
        await run;
    }

    [Fact]
    public async Task Cancel_ShowsItWasHeard()
    {
        var gate = new TaskCompletionSource();
        var viewModel = New((_, _, _) => gate.Task);
        var run = viewModel.RunAsync();

        viewModel.Cancel();

        Assert.Equal("Cancelling…", viewModel.Title);
        Assert.False(viewModel.CancelCommand.CanExecute(null));
        gate.SetResult();
        await run;
    }
}
