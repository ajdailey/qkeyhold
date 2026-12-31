using QKeyhold.Core.Util.Os;

namespace QKeyhold.Ui.Secrets;

/// <summary>Asks for the <see cref="SecureKeyboard"/> while the user can type into a field.</summary>
internal sealed class SecureEntry
{
    private readonly SecretWindow _window;
    private readonly SecureKeyboard _keyboard;

    /// <summary>Follows a field.</summary>
    /// <param name="window">Its focus and window. A field that is disabled or hidden loses the focus.</param>
    /// <param name="keyboard">The system's switch.</param>
    internal SecureEntry(SecretWindow window, SecureKeyboard keyboard)
    {
        (_window, _keyboard) = (window, keyboard);
        window.Changed += Apply;
    }

    private void Apply()
    {
        _keyboard.Set(this, _window.IsTyping);
        if (_window.IsUnknown)
        {
            _keyboard.Miss("a password field is in no window");
        }
    }
}
