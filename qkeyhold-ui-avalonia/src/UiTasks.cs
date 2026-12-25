using Microsoft.Extensions.Logging;
using QKeyhold.App.Log;

namespace QKeyhold.Ui;

/// <summary>
/// Runs the toolkit's tasks that start on the UI thread, such as those of the clipboard. A failure
/// is logged; the task itself is not awaited by the caller.
/// </summary>
/// <param name="activity">The trail of UI operations.</param>
/// <param name="log">Receives the failures.</param>
internal sealed class UiTasks(UiActivity activity, ILogger log)
{
    /// <summary>Starts a task. Call on the UI thread.</summary>
    /// <param name="name">Names it in the log and the trail.</param>
    /// <param name="work">The task, whose parts between two waits run on the UI thread.</param>
    /// <param name="failed">Called on the UI thread after a failure was logged.</param>
    internal void Start(string name, Func<Task> work, Action? failed = null) =>
        _ = RunAsync(name, work, failed);

    private async Task RunAsync(string name, Func<Task> work, Action? failed)
    {
        try
        {
            var task = Task.CompletedTask;
            activity.Run(name, () => task = work());
            await task;
            return;
        }
        catch (Exception e)
        {
            log.LogWarning(e, "The UI task {Name} failed", name);
        }
        try
        {
            activity.Run(name, () => failed?.Invoke());
        }
        catch (Exception e)
        {
            log.LogError(e, "Reporting the failure of {Name} failed", name);
        }
    }
}
