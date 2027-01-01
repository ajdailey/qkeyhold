namespace QKeyhold.Core.Util.Os;

/// <summary>How a system tells that it sleeps or that the session is locked.</summary>
public enum DesktopSource
{
    /// <summary>Windows: messages to a window.</summary>
    WindowMessages,

    /// <summary>macOS: notifications of the workspace.</summary>
    Workspace,

    /// <summary>Linux: signals of logind and of the screen saver on D-Bus.</summary>
    MessageBus,
}

/// <summary>What happens to the session of the user.</summary>
public enum DesktopChange
{
    /// <summary>The computer goes to sleep.</summary>
    Sleeps,

    /// <summary>The computer is awake again.</summary>
    Wakes,

    /// <summary>The session is locked, or another user takes the screen.</summary>
    Locks,
}

/// <summary>Follows the session of the user. One class per system implements it.</summary>
public interface IDesktopWatch
{
    /// <summary>Starts to follow the session. Call it once, on the UI thread; it does not wait.</summary>
    /// <param name="told">
    /// Takes each change, on any thread. The system waits with its sleep for the function it gets, where it
    /// can wait, but not longer than some seconds.
    /// </param>
    /// <param name="missing">
    /// Takes each <see cref="DesktopChange"/> the system does not tell of, and why, once when it is missing.
    /// The same change with null says that the system tells of it again. On any thread.
    /// </param>
    /// <returns>The end of it, for the UI thread.</returns>
    IDisposable Start(Action<DesktopChange, Action> told, Action<DesktopChange, string?> missing);
}
