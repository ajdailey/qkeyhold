namespace QKeyhold.App.View;

/// <summary>
/// Counts the background tasks the user waits for. Confined to the UI thread.
/// </summary>
/// <param name="changed">Called with true when the first starts, with false when the last ends.</param>
public sealed class BusyCounter(Action<bool> changed)
{
    private int _count;

    /// <summary>Adds a task.</summary>
    public void Raise()
    {
        if (_count++ == 0)
        {
            changed(true);
        }
    }

    /// <summary>Removes a task.</summary>
    /// <exception cref="InvalidOperationException">No task is counted.</exception>
    public void Lower()
    {
        if (_count == 0)
        {
            throw new InvalidOperationException("No task is counted");
        }
        if (--_count == 0)
        {
            changed(false);
        }
    }
}
