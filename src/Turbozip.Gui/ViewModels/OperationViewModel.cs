using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbozip.Application.UseCases;

namespace Turbozip.Gui.ViewModels;

public delegate Task Operation(IProgress<ProgressInfo> progress, Action<string> warn, CancellationToken ct);

public enum OperationState { Running, Succeeded, Failed, Cancelled }

/// <summary>
/// The engine only leaves its last report and its warnings here; <see cref="Refresh"/>, called on a timer by the view,
/// shows them. So the UI thread is not flooded.
/// </summary>
public sealed partial class OperationViewModel : ObservableObject, IProgress<ProgressInfo>
{
    private readonly Operation _operation;
    private readonly string _doneTitle;
    private readonly TimeProvider _time;
    private readonly CancellationTokenSource _cancel = new();
    private readonly ConcurrentQueue<string> _warnings = new();
    private readonly TaskCompletionSource _completion = new();
    private volatile ProgressInfo? _latest;
    private long _startedAt;

    public OperationViewModel(string runningTitle, string doneTitle, Operation operation, TimeProvider? time = null)
    {
        Title = runningTitle;
        _doneTitle = doneTitle;
        _operation = operation;
        _time = time ?? TimeProvider.System;
    }

    public event Action? Closed;

    public Task Completion => _completion.Task;

    public ObservableCollection<string> Warnings { get; } = [];

    [ObservableProperty]
    public partial string Title { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CloseCommand), nameof(CancelCommand))]
    [NotifyPropertyChangedFor(nameof(IsRunning))]
    public partial OperationState State { get; private set; }

    public bool IsRunning => State == OperationState.Running;

    [ObservableProperty]
    public partial double Fraction { get; private set; }

    [ObservableProperty]
    public partial string Percent { get; private set; } = "0%";

    [ObservableProperty]
    public partial string Processed { get; private set; } = "";

    [ObservableProperty]
    public partial string Speed { get; private set; } = "";

    [ObservableProperty]
    public partial string TimeLeft { get; private set; } = "Estimating…";

    [ObservableProperty]
    public partial string CurrentEntry { get; private set; } = "";

    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    [ObservableProperty]
    public partial string? ErrorMessage { get; private set; }

    /// <summary>Never throws: how it ended is in <see cref="State"/>.</summary>
    public async Task RunAsync()
    {
        _startedAt = _time.GetTimestamp();
        var state = OperationState.Succeeded;
        try
        {
            // The engine scans the inputs synchronously: never on the UI thread.
            await Task.Run(() => _operation(this, _warnings.Enqueue, _cancel.Token));
        }
        catch (OperationCanceledException)
        {
            state = OperationState.Cancelled;
        }
        catch (Exception e)
        {
            state = OperationState.Failed;
            ErrorMessage = e.Message;
        }

        Refresh();
        Finish(state);
        _completion.SetResult();
    }

    public void Report(ProgressInfo value) => _latest = value;

    public void Refresh()
    {
        // The final figures are set once, by the end of the run.
        if (!IsRunning)
            return;

        while (_warnings.TryDequeue(out var warning))
            Warnings.Add(warning);

        if (_latest is not { } latest)
            return;

        var elapsed = _time.GetElapsedTime(_startedAt).TotalSeconds;
        var speed = elapsed > 0 ? latest.ProcessedBytes / elapsed : 0;
        Fraction = latest.TotalBytes > 0 ? Math.Clamp((double)latest.ProcessedBytes / latest.TotalBytes, 0, 1) : 0;
        Percent = $"{(int)(Fraction * 100)}%";
        Processed = $"{Format.Size(latest.ProcessedBytes)} of {Format.Size(latest.TotalBytes)}";
        Speed = $"{Format.Size((long)speed)}/s";
        // A stalled start can put the estimate beyond what a TimeSpan holds, and it would mean nothing anyway.
        var left = elapsed >= 1 && speed > 0 ? (latest.TotalBytes - latest.ProcessedBytes) / speed : double.PositiveInfinity;
        TimeLeft = left < 100 * 3600 ? Format.Duration(TimeSpan.FromSeconds(left)) : "Estimating…";
        CurrentEntry = latest.CurrentEntry;
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    public void Cancel()
    {
        if (!CanCancel)
            return;

        // Stopping may take a moment: say the click was heard.
        Title = "Cancelling…";
        _cancel.Cancel();
        CancelCommand.NotifyCanExecuteChanged();
    }

    private bool CanCancel => IsRunning && !_cancel.IsCancellationRequested;

    [RelayCommand(CanExecute = nameof(IsOver))]
    private void Close() => Closed?.Invoke();

    private bool IsOver => !IsRunning;

    private void Finish(OperationState state)
    {
        if (state == OperationState.Succeeded)
        {
            Fraction = 1;
            Percent = "100%";
            var total = _latest?.TotalBytes ?? 0;
            var elapsed = _time.GetElapsedTime(_startedAt);
            var speed = (long)(total / Math.Max(elapsed.TotalSeconds, 0.001));
            Summary = $"{Format.Size(total)} in {Format.Duration(elapsed)}, at {Format.Size(speed)}/s on average.";
        }

        Title = state switch
        {
            OperationState.Succeeded => _doneTitle,
            OperationState.Cancelled => "Cancelled",
            _ => "Operation failed",
        };
        State = state;
    }
}
