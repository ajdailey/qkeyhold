using Avalonia.Input;
using Avalonia.Interactivity;

namespace QKeyhold.Ui.Secrets;

/// <summary>
/// macOS: takes the repeats of a held text key, so that the system does not offer accents for it.
/// The list would show a letter of the password, and it stays open after the key is released. The
/// toolkit passes a key on to the input method only when nobody has taken it.
/// </summary>
internal sealed class SecretHeldKey
{
    /// <summary>
    /// The longest time between two repeats. The slowest settings of macOS are 1.8 seconds for the
    /// first and for each later one. A press after that is a new one, whose release was not told.
    /// </summary>
    private static readonly TimeSpan _longestWait = TimeSpan.FromSeconds(2);

    private readonly InputElement _field;
    private readonly SecretInputMethod _inputMethod;
    private readonly TimeProvider _clock;

    /// <summary>The last key that went down when it was one for text, until something else happens.</summary>
    private PhysicalKey _down;
    private long _downAt;

    /// <summary>Follows the keys of a field.</summary>
    /// <param name="field">The field.</param>
    /// <param name="window">Its focus and window.</param>
    /// <param name="inputMethod">Tells whether a dead key waits for its letter.</param>
    /// <param name="clock">Tells how long ago the key went down; null for the system's.</param>
    internal SecretHeldKey(
        InputElement field,
        SecretWindow window,
        SecretInputMethod inputMethod,
        TimeProvider? clock = null
    )
    {
        (_field, _inputMethod, _clock) = (field, inputMethod, clock ?? TimeProvider.System);
        field.AddHandler(
            InputElement.KeyDownEvent,
            Press,
            RoutingStrategies.Bubble,
            handledEventsToo: true
        );
        // macOS tells no release while Cmd is down. Cmd and a key pressed with it end the repeats.
        field.AddHandler(
            InputElement.KeyUpEvent,
            Release,
            RoutingStrategies.Bubble,
            handledEventsToo: true
        );
        window.Changed += () => _down = PhysicalKey.None;
    }

    private void Press(object? sender, KeyEventArgs e)
    {
        var repeats =
            _down != PhysicalKey.None
            && e.PhysicalKey == _down
            && _clock.GetElapsedTime(_downAt) <= _longestWait;
        var isText = IsText(e);
        (_down, _downAt) = (isText ? e.PhysicalKey : PhysicalKey.None, _clock.GetTimestamp());
        if (repeats && isText && _field.IsFocused && !_inputMethod.IsComposing)
        {
            e.Handled = true;
        }
    }

    /// <summary>A key that went down earlier can go up while the last one is held.</summary>
    private void Release(object? sender, KeyEventArgs e)
    {
        if (e.PhysicalKey == _down)
        {
            _down = PhysicalKey.None;
        }
    }

    /// <summary>An input method that composes, such as a Japanese one, needs its keys.</summary>
    private static bool IsText(KeyEventArgs e) =>
        e.Key != Key.ImeProcessed
        && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) == 0
        && e.KeySymbol is { Length: > 0 } symbol
        && !char.IsControl(symbol[0]);
}
