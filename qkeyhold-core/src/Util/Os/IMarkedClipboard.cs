namespace QKeyhold.Core.Util.Os;

/// <summary>
/// The system's clipboard, asked for data that this process has put there with a mark. No call waits for
/// another program. For the thread that put the data there.
/// </summary>
public interface IMarkedClipboard
{
    /// <summary>
    /// Empties the clipboard if it has marked data of this process. What another program has put there stays,
    /// and what this process has put there without the mark.
    /// </summary>
    /// <returns>
    /// Null when no marked data of this process is left, else why that is not known or was refused. Try again
    /// later then.
    /// </returns>
    string? TakeBack();
}
