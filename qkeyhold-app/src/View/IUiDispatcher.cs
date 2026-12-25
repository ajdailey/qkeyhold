namespace QKeyhold.App.View;

/// <summary>
/// The only route onto the UI thread. There is no synchronous variant: background work never waits
/// for the UI thread.
/// </summary>
public interface IUiDispatcher
{
    /// <summary>True when the caller is on the UI thread.</summary>
    bool IsUiThread { get; }

    /// <summary>
    /// Runs a task on the UI thread after the current event; callable from any thread. The task is
    /// dropped once the UI has shut down.
    /// </summary>
    /// <param name="name">Names the task in the trail of the UI thread's watchdog.</param>
    /// <param name="task">The task.</param>
    void Post(string name, Action task);
}
