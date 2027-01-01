namespace QKeyhold.Core.Util.Os;

/// <summary>What the system says about marked data of this process.</summary>
internal enum ClipboardHold
{
    /// <summary>The system did not answer.</summary>
    Unknown,

    /// <summary>It is there.</summary>
    Ours,

    /// <summary>Another program emptied the clipboard, or this process put something else there.</summary>
    Gone,
}

/// <summary>
/// Windows: marked data of this process is there while a window of this process owns the clipboard and the mark is
/// one of its formats. The owner changes only when a program empties the clipboard, so a program that
/// has it open, or reads it, changes nothing. The number the system counts up with each change is no proof:
/// it can move when a text is pasted that was promised only.
/// </summary>
/// <param name="calls">The calls of the system.</param>
/// <param name="mark">The name of a format that this process puts only beside the data to take back.</param>
internal sealed class WindowsClipboard(IWindowsClipboardCalls calls, string mark) : IMarkedClipboard
{
    private uint _format;

    /// <inheritdoc/>
    public string? TakeBack()
    {
        if (Ask() == ClipboardHold.Gone)
        {
            return null;
        }
        if (!calls.Open())
        {
            return $"opening gave error {calls.Error}";
        }
        try
        {
            // Another program can have come first. From here on none can.
            return Ask() switch
            {
                ClipboardHold.Gone => null,
                ClipboardHold.Unknown => $"asking gave error {calls.Error}",
                _ => calls.Empty() ? null : $"emptying gave error {calls.Error}",
            };
        }
        finally
        {
            calls.Close();
        }
    }

    /// <summary>Asks whose data is there. The clipboard need not be open.</summary>
    internal ClipboardHold Ask()
    {
        var owner = calls.Owner();
        if (owner == 0)
        {
            return calls.Error == 0 ? ClipboardHold.Gone : ClipboardHold.Unknown;
        }
        var process = calls.ProcessOf(owner);
        if (process == 0)
        {
            return ClipboardHold.Unknown;
        }
        if (process != Environment.ProcessId)
        {
            return ClipboardHold.Gone;
        }
        if (_format == 0)
        {
            _format = calls.Register(mark);
            if (_format == 0)
            {
                return ClipboardHold.Unknown;
            }
        }
        if (calls.Has(_format))
        {
            return ClipboardHold.Ours;
        }
        return calls.Error == 0 ? ClipboardHold.Gone : ClipboardHold.Unknown;
    }
}
