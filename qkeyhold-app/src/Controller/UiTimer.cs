using System.Diagnostics.CodeAnalysis;
using QKeyhold.App.View;
using QKeyhold.Core.Concurrency;

namespace QKeyhold.App.Controller;

/// <summary>Calls back once after a time. Confined to the UI thread.</summary>
/// <param name="name">Names it in the log.</param>
/// <param name="workers">Runs the wait; once they are closed it never calls.</param>
/// <param name="ui">Brings the call to the UI thread.</param>
/// <param name="clock">Measures the time.</param>
[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "Stop cancels the wait, which still holds the token then."
)]
internal sealed class UiTimer(string name, Workers workers, IUiDispatcher ui, TimeProvider clock)
{
    private CancellationTokenSource? _wait;

    /// <summary>Starts the time, in place of one that runs.</summary>
    /// <param name="time">The time.</param>
    /// <param name="due">Called on the UI thread, unless <see cref="Stop"/> or another start came first.</param>
    internal void Start(TimeSpan time, Action due)
    {
        Stop();
        var wait = new CancellationTokenSource();
        _wait = wait;
        workers.TryStart(name, async stop =>
        {
            using var ends = CancellationTokenSource.CreateLinkedTokenSource(stop, wait.Token);
            try
            {
                await Task.Delay(time, clock, ends.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Stopped, or the program ends.
                return;
            }
            ui.Post(name, () =>
            {
                if (_wait == wait)
                {
                    _wait = null;
                    due();
                }
            });
        });
    }

    /// <summary>Ends the time without a call.</summary>
    internal void Stop()
    {
        _ = _wait?.CancelAsync();
        _wait = null;
    }
}
