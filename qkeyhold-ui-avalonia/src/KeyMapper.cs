using Avalonia.Input;
using QKeyhold.App.Command;

namespace QKeyhold.Ui;

/// <summary>Translates key events for the shortcuts.</summary>
/// <param name="mac">True where Cmd is the modifier of the shortcuts.</param>
internal sealed class KeyMapper(bool mac)
{
    /// <summary>The modifier of the shortcuts.</summary>
    internal KeyModifiers Command => mac ? KeyModifiers.Meta : KeyModifiers.Control;

    /// <summary>Returns the stroke of a shortcut, or null for a key that cannot be one.</summary>
    /// <param name="e">The event.</param>
    internal KeyStroke? Stroke(KeyEventArgs e)
    {
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if ((e.KeyModifiers & ~KeyModifiers.Shift) != Command)
        {
            return null;
        }
        return Letter(e) switch
        {
            Key.Q => new KeyStroke(StrokeKey.Q, shift),
            _ => null,
        };
    }

    /// <summary>
    /// Returns the letter key; on a layout of another script, the one in its place on a US keyboard.
    /// </summary>
    private static Key Letter(KeyEventArgs e) =>
        e.Key is (>= Key.A and <= Key.Z) || e.KeySymbol is [> ' ' and < '\u007f']
            ? e.Key
            : e.PhysicalKey.ToQwertyKey();
}
