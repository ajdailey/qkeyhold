using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;

namespace QKeyhold.Ui.Platform;

/// <summary>
/// Tells the repeats of a held key from its press, which the toolkit does not. Only the key that went down last
/// repeats. Drops the repeats of a key that has done its work: <see cref="Spend"/> was called, or it closed a dialog.
/// </summary>
/// <remarks>
/// A release can go to another program, and macOS tells none while Cmd is down. A press that is taken for a repeat
/// because of that is lost once: its own release is told. The release is also lost while a closed dialog gives the
/// focus back, so after <see cref="Pause"/> without a repeat the next press counts.
/// </remarks>
internal static class HeldKey
{
    /// <summary>Longer than the systems wait before the first repeat.</summary>
    internal static readonly TimeSpan Pause = TimeSpan.FromSeconds(3);

    private static PhysicalKey _down;

    /// <summary>When it last went down or repeated.</summary>
    private static long _at;

    /// <summary>The window in which the key went down.</summary>
    private static Window? _window;

    /// <summary>That window's owner, which gets the repeats when a dialog closes with the press.</summary>
    private static WindowBase? _owner;

    /// <summary>Whether the repeats of the key are dropped.</summary>
    private static bool _isSpent;

    /// <summary>Whether the last event of a key was such a repeat. Some systems tell its text all the same.</summary>
    private static bool _isDropped;

    /// <summary>Whether the key that is going down now was down already. Ask only while that event is handled.</summary>
    internal static bool IsRepeat { get; private set; }

    /// <summary>Measures the pause. A test sets its own.</summary>
    internal static TimeProvider Clock { get; set; } = TimeProvider.System;

    /// <summary>Starts it for all windows. Call it once, before all other class handlers for keys.</summary>
    internal static void Register()
    {
        Listen<Window>(window => window);
        // The keys of a context menu do not pass the window.
        Listen<ContextMenu>(menu => menu.FindLogicalAncestorOfType<Window>());
        InputElement.TextInputEvent.AddClassHandler<Window>(
            (_, e) => e.Handled |= _isDropped,
            RoutingStrategies.Tunnel
        );
        // Back from another program, where the key can have gone up. The owner of a dialog that closes with the press
        // becomes active too, and the key is still down.
        WindowBase.IsActiveProperty.Changed.AddClassHandler<Window>(
            (window, _) =>
            {
                if (window.IsActive && window == _window)
                {
                    Forget();
                }
            }
        );
    }

    /// <summary>
    /// Drops the repeats of the key that is down, in every control, until it goes up or another key goes down. Without
    /// effect when none is.
    /// </summary>
    internal static void Spend() => _isSpent = _down != PhysicalKey.None;

    private static void Listen<T>(Func<T, Window?> window)
        where T : InputElement
    {
        InputElement.KeyDownEvent.AddClassHandler<T>(
            (target, e) => Down(window(target), e),
            RoutingStrategies.Tunnel,
            handledEventsToo: true
        );
        InputElement.KeyUpEvent.AddClassHandler<T>(
            (_, e) =>
            {
                _isDropped = false;
                if (e.PhysicalKey == _down || e.Key is Key.LWin or Key.RWin)
                {
                    Forget();
                }
            },
            RoutingStrategies.Tunnel,
            handledEventsToo: true
        );
    }

    private static void Down(Window? window, KeyEventArgs e)
    {
        IsRepeat =
            e.PhysicalKey != PhysicalKey.None
            && e.PhysicalKey == _down
            && Clock.GetElapsedTime(_at) < Pause
            && (window == _window || (window is not null && window == _owner));
        // In the owner the press was for the dialog.
        _isDropped = IsRepeat && (_isSpent || window != _window);
        if (_isDropped)
        {
            _at = Clock.GetTimestamp();
            e.Handled = true;
            return;
        }
        // Another modifier key leaves the repeats going, and a key without a place is not one of the keyboard.
        if (
            e.PhysicalKey != PhysicalKey.None
            && e.Key
                is not (
                    Key.LeftShift
                    or Key.RightShift
                    or Key.LeftCtrl
                    or Key.RightCtrl
                    or Key.LeftAlt
                    or Key.RightAlt
                )
        )
        {
            (_down, _window, _owner) = (e.PhysicalKey, window, window?.Owner);
            _at = Clock.GetTimestamp();
            _isSpent &= IsRepeat;
        }
    }

    private static void Forget()
    {
        (_down, _window, _owner) = (PhysicalKey.None, null, null);
        _isSpent = _isDropped = false;
    }
}
