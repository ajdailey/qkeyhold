namespace QKeyhold.Ui.Secrets;

/// <summary>
/// Waits for texts of the clipboard. One that comes after <see cref="Drop"/> or too late is not
/// looked at.
/// </summary>
/// <param name="accepts">Whether the field takes a text now.</param>
/// <param name="insert">Takes the text, or null when the clipboard has none; true when it was taken.</param>
/// <param name="refused">Tells that the clipboard failed.</param>
/// <param name="ended">Tells that a paste ended, and whether a text was taken.</param>
internal sealed class SecretPaste(
    Func<bool> accepts,
    Func<string?, bool> insert,
    Action refused,
    Action<bool> ended
)
{
    /// <summary>Changes with each drop.</summary>
    private int _generation;
    private int _running;

    /// <summary>True while a text is on its way.</summary>
    internal bool IsRunning => _running > 0;

    /// <summary>How long a paste waits; then it counts as failed.</summary>
    internal TimeSpan Bound { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Drops every text on its way.</summary>
    /// <returns>True when there was one. The caller tells the end.</returns>
    internal bool Drop()
    {
        _generation++;
        var running = IsRunning;
        _running = 0;
        return running;
    }

    /// <summary>Pastes a text that comes later. It does not fail.</summary>
    /// <param name="read">Reads the text.</param>
    internal async Task RunAsync(Func<Task<string?>> read)
    {
        if (!accepts())
        {
            return;
        }
        var generation = _generation;
        _running++;
        string? text = null;
        var failed = false;
        try
        {
            text = await read().WaitAsync(Bound);
        }
        catch (Exception)
        {
            // Each system fails in its own way. The owner tells the user; the exception is not
            // passed on, as it could quote the clipboard.
            failed = true;
        }
        if (generation != _generation)
        {
            return;
        }
        _running--;
        try
        {
            End(text, failed);
        }
        catch (Exception e)
        {
            // A handler of the owner failed, and nobody awaits a paste.
            SecretLater.Throw(e);
        }
    }

    private void End(string? text, bool failed)
    {
        var taken = false;
        try
        {
            if (!accepts())
            {
                return;
            }
            if (failed)
            {
                refused();
            }
            else
            {
                // The owner can drop the paste while it is told of the change.
                var generation = _generation;
                taken = insert(text) && generation == _generation;
            }
        }
        finally
        {
            ended(taken);
        }
    }
}
