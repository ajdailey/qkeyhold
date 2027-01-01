using Avalonia;
using Avalonia.Controls;
using Microsoft.Extensions.Logging;
using QKeyhold.Core.Logging;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Ui.Platform;

/// <summary>What the system shows as the preview of a window in place of its content.</summary>
internal interface IMinimizedPicture
{
    /// <summary>Gives a window the picture, for as long as it lives.</summary>
    /// <param name="window">The window.</param>
    /// <param name="minimizes">Called before the window is minimized, where the system tells.</param>
    /// <exception cref="InvalidOperationException">The system did not take it.</exception>
    void Set(Window window, Action minimizes);

    /// <summary>Changes what the previews of a window with the picture show.</summary>
    /// <param name="window">The window.</param>
    /// <param name="isOn">True for the picture, false for the content.</param>
    /// <exception cref="InvalidOperationException">The system did not take it.</exception>
    void Switch(Window window, bool isOn);
}

/// <summary>A window that hides something when it is minimized.</summary>
internal interface IMinimizedWindow
{
    /// <summary>
    /// Hides what must not stay on a picture of the window. Called before the window is minimized, where the
    /// system tells, and once it is.
    /// </summary>
    void Minimizes();
}

/// <summary>
/// Keeps the content of every window out of the previews of the taskbar and of the Dock. A minimized window
/// draws nothing, so the system would go on to show its last picture for hours.
/// </summary>
internal static class MinimizedPicture
{
    /// <summary>The open windows with the picture.</summary>
    private static readonly HashSet<Window> _windows = [];

    private static IMinimizedPicture? _picture;
    private static ILogger? _log;

    /// <summary>Whether the previews show the picture, or the content. A change counts for open windows too.</summary>
    internal static bool IsOn
    {
        get;
        set
        {
            field = value;
            foreach (var window in _windows)
            {
                Report(Try(() => _picture?.Switch(window, value)));
            }
        }
    } = true;

    static MinimizedPicture()
    {
        // It comes before the window shows for the first time, for each kind of window.
        Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) => Set(window));
        Window.WindowStateProperty.Changed.AddClassHandler<Window>(
            (window, change) =>
            {
                if (change.GetNewValue<WindowState>() == WindowState.Minimized)
                {
                    (window as IMinimizedWindow)?.Minimizes();
                }
            }
        );
    }

    /// <summary>Returns the class for a platform, or null where the system has nothing of the kind.</summary>
    /// <param name="os">The platform's values.</param>
    /// <param name="icon">Opens the icon of the program, a PNG, in one of <see cref="PlainPicture.Sides"/>.</param>
    /// <param name="log">Receives failures.</param>
    internal static IMinimizedPicture? Create(OsTraits os, Func<int, Stream> icon, ILogger log) =>
        os.DesktopSource switch
        {
            DesktopSource.WindowMessages => new WindowsMinimizedPicture(icon, log),
            DesktopSource.Workspace => new MacMinimizedPicture(icon),
            _ => null,
        };

    /// <summary>Gives the picture to every window that opens from now on.</summary>
    /// <param name="picture">The class, or null.</param>
    /// <param name="log">Receives the first failure.</param>
    internal static void Use(IMinimizedPicture? picture, ILogger log) =>
        (_picture, _log) = (picture, log);

    /// <summary>Gives a window the picture, or tries again once it is open. The second failure goes to the log.</summary>
    private static void Set(Window window)
    {
        if (_picture is not { } picture)
        {
            return;
        }
        if (Try(Give) is not null)
        {
            window.Opened += (_, _) => Report(Try(Give));
        }

        void Give()
        {
            picture.Set(window, () => (window as IMinimizedWindow)?.Minimizes());
            if (!IsOn)
            {
                picture.Switch(window, isOn: false);
            }
            _windows.Add(window);
            window.Closed += (_, _) => _windows.Remove(window);
        }
    }

    private static void Report(Exception? failure)
    {
        if (failure is not null)
        {
            _log?.LogWarning(
                FailureText.Quiet(failure),
                "The system can show the last content of a minimized window"
            );
            _log = null;
        }
    }

    private static Exception? Try(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (Exception e)
        {
            // The window hides what is secret when it is minimized, so the program can go on.
            return e;
        }
    }
}
