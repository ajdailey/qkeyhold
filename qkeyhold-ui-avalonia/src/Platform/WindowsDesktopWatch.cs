using System.Runtime.InteropServices;
using Avalonia.Controls;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Ui.Platform;

/// <summary>
/// Windows: the messages about power and about the session, which the main window gets. The system does not
/// wait for the clearing of the memory, only for the return of the call.
/// </summary>
/// <param name="window">The main window, which is open.</param>
internal sealed class WindowsDesktopWatch(TopLevel window) : IDesktopWatch
{
    private const uint _power = 0x0218;
    private const nint _suspends = 4;
    private const nint _resumedForUser = 7;
    private const nint _resumed = 18;
    private const uint _session = 0x02B1;
    private const nint _consoleDisconnects = 2;
    private const nint _remoteDisconnects = 4;
    private const nint _logsOff = 6;
    private const nint _locks = 7;

    /// <summary>Draw the whole window before the call returns.</summary>
    private const uint _drawNow = 0x0001 | 0x0100;

    /// <summary>Tell of the session of this program alone.</summary>
    private const int _thisSession = 0;

    /// <inheritdoc/>
    public IDisposable Start(
        Action<DesktopChange, Action> told,
        Action<DesktopChange, string?> missing
    )
    {
        Win32Properties.CustomWndProcHookCallback hook = (
            nint _,
            uint message,
            nint what,
            nint _,
            ref bool _
        ) =>
        {
            if (Translate(message, what) is { } change)
            {
                told(change, () => { });
                // Without a window the call would draw the desktop.
                if (
                    change == DesktopChange.Sleeps
                    && window.TryGetPlatformHandle()?.Handle is { } shown and not 0
                )
                {
                    // The system goes on with the sleep after the return, and would show the last picture at the wake.
                    RedrawWindow(shown, 0, 0, _drawNow);
                }
            }
            return 0;
        };
        Win32Properties.AddWndProcHookCallback(window, hook);
        var handle = window.TryGetPlatformHandle()?.Handle ?? 0;
        var isRegistered = handle != 0 && WTSRegisterSessionNotification(handle, _thisSession);
        if (!isRegistered)
        {
            missing(DesktopChange.Locks, $"error {Marshal.GetLastPInvokeError()}");
        }
        return new End(() =>
        {
            Win32Properties.RemoveWndProcHookCallback(window, hook);
            if (isRegistered)
            {
                WTSUnRegisterSessionNotification(handle);
            }
        });
    }

    /// <summary>What a message says, or null.</summary>
    /// <param name="message">The number of the message.</param>
    /// <param name="what">Its first parameter.</param>
    internal static DesktopChange? Translate(uint message, nint what) =>
        (message, what) switch
        {
            (_power, _suspends) => DesktopChange.Sleeps,
            (_power, _resumed or _resumedForUser) => DesktopChange.Wakes,
            (_session, _locks or _consoleDisconnects or _remoteDisconnects or _logsOff) =>
                DesktopChange.Locks,
            _ => null,
        };

    [DllImport("wtsapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSRegisterSessionNotification(nint window, int flags);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RedrawWindow(nint window, nint area, nint region, uint flags);

    [DllImport("wtsapi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSUnRegisterSessionNotification(nint window);
}

/// <summary>Runs something at a dispose, once.</summary>
/// <param name="action">What to run.</param>
internal sealed class End(Action action) : IDisposable
{
    private Action? _action = action;

    /// <inheritdoc/>
    public void Dispose()
    {
        var run = _action;
        _action = null;
        run?.Invoke();
    }
}
