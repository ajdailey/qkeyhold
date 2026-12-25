using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace QKeyhold.Ui;

/// <summary>
/// Windows and Linux: gives Alt to a control that reads it itself, except for a tap of the left Alt
/// key alone, which opens the menu bar. Anything between down and up makes it no tap: another key, a
/// click, the wheel, a change of focus, another window. The owner passes on the keys from a class
/// handler, because the toolkit's own access key handler listens on the window too.
/// </summary>
internal sealed class AltTap
{
    private readonly Func<bool> _takesAlt;
    private readonly Action _tapped;
    private bool _held;
    private bool _taken;
    private bool _armed;

    /// <summary>Watches a window.</summary>
    /// <param name="window">The window.</param>
    /// <param name="takesAlt">Returns true while a control that reads Alt has the focus.</param>
    /// <param name="tapped">Called for a tap.</param>
    internal AltTap(Window window, Func<bool> takesAlt, Action tapped)
    {
        _takesAlt = takesAlt;
        _tapped = tapped;
        window.Deactivated += (_, _) =>
        {
            // The release goes to the other window.
            _held = false;
            _taken = false;
            Disarm();
        };
        window.AddHandler(
            InputElement.PointerPressedEvent,
            (_, _) => Disarm(),
            RoutingStrategies.Tunnel,
            handledEventsToo: true
        );
        window.AddHandler(
            InputElement.PointerWheelChangedEvent,
            (_, _) => Disarm(),
            RoutingStrategies.Tunnel,
            handledEventsToo: true
        );
        window.AddHandler(
            InputElement.LostFocusEvent,
            (_, _) => Disarm(),
            RoutingStrategies.Bubble,
            handledEventsToo: true
        );
    }

    /// <summary>
    /// Takes a key press before the toolkit, which would show the menu's letters for any Alt key.
    /// </summary>
    internal void Down(KeyEventArgs e)
    {
        if (e.Key is not (Key.LeftAlt or Key.RightAlt))
        {
            Disarm();
            return;
        }
        // A held key repeats, which does not arm it again after a click or a change of focus.
        var repeats = _held;
        _held = true;
        if (!_takesAlt())
        {
            return;
        }
        _armed = e.Key == Key.LeftAlt && (_armed || !repeats) && IsAlone(e.KeyModifiers);
        _taken = true;
        e.Handled = true;
    }

    /// <summary>Takes a key release.</summary>
    internal void Up(KeyEventArgs e)
    {
        if (e.Key is not (Key.LeftAlt or Key.RightAlt))
        {
            return;
        }
        _held = false;
        if (!_taken)
        {
            return;
        }
        _taken = false;
        e.Handled = true;
        if (_armed)
        {
            _armed = false;
            _tapped();
        }
    }

    private static bool IsAlone(KeyModifiers held) => (held & ~KeyModifiers.Alt) == 0;

    private void Disarm() => _armed = false;
}
