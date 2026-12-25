using System.Diagnostics;
using Microsoft.Extensions.Logging;
using QKeyhold.App.View;
using QKeyhold.Core.Concurrency;

namespace QKeyhold.App.Log;

/// <summary>
/// Reports a UI thread that does not respond. A worker posts a probe to the UI thread at each
/// interval. When the probe has not run within the bound, the watchdog logs a warning with the trail
/// of UI operations, and then the whole delay once the probe runs.
/// </summary>
/// <param name="ui">Posts the probes.</param>
/// <param name="activity">The trail of UI operations.</param>
/// <param name="log">Receives the reports.</param>
/// <param name="interval">The time between probes.</param>
/// <param name="bound">The delay reported as a stall.</param>
public sealed class EventLoopWatchdog(
    IUiDispatcher ui,
    UiActivity activity,
    ILogger log,
    TimeSpan interval,
    TimeSpan bound
)
{
    /// <summary>The default time between probes.</summary>
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>The default delay reported as a stall.</summary>
    public static readonly TimeSpan DefaultBound = TimeSpan.FromMilliseconds(100);

    /// <summary>Watches until the workers close.</summary>
    /// <param name="workers">Runs the watchdog.</param>
    /// <returns>False when the workers are closed.</returns>
    public bool Start(Workers workers) => workers.TryStart("ui-watchdog", WatchAsync);

    private async Task WatchAsync(CancellationToken stop)
    {
        while (true)
        {
            var ran = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var posted = Stopwatch.GetTimestamp();
            ui.Post(UiActivity.Probe, ran.SetResult);
            await Task.WhenAny(ran.Task, Task.Delay(bound, stop));
            stop.ThrowIfCancellationRequested();
            if (!ran.Task.IsCompleted)
            {
                log.LogWarning(
                    "UI thread stalled for {Millis} ms {Trail}",
                    Millis(posted),
                    activity.Trail()
                );
                await ran.Task.WaitAsync(stop);
                log.LogInformation("UI thread responded after {Millis} ms", Millis(posted));
            }
            await Task.Delay(interval, stop);
        }
    }

    private static long Millis(long since) =>
        (long)Stopwatch.GetElapsedTime(since).TotalMilliseconds;
}
