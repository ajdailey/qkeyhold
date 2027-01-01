namespace QKeyhold.Core.Util.Os;

/// <summary>
/// The calls of Windows for its clipboard. Only <see cref="Empty"/> needs it open.
/// </summary>
internal interface IWindowsClipboardCalls
{
    /// <summary>The error of the last call, or 0.</summary>
    int Error { get; }

    /// <summary>The number of a format, the same in all programs, or 0 after a failure.</summary>
    /// <param name="format">Its name.</param>
    uint Register(string format);

    /// <summary>The window that emptied the clipboard last, or 0 without one or after a failure.</summary>
    nint Owner();

    /// <summary>The process of a window, or 0 when the window is gone.</summary>
    /// <param name="window">The window.</param>
    int ProcessOf(nint window);

    /// <summary>Tells whether the clipboard has a format; false after a failure too.</summary>
    /// <param name="format">Its number.</param>
    bool Has(uint format);

    /// <summary>
    /// Opens the clipboard, or returns false at once, as while another program has it open. No other program can
    /// open it until <see cref="Close"/>.
    /// </summary>
    bool Open();

    /// <summary>Empties the open clipboard.</summary>
    bool Empty();

    /// <summary>Lets other programs use it again.</summary>
    void Close();
}
