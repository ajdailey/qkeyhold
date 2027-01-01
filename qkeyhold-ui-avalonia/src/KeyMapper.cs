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
        if (e.Key == Key.Tab)
        {
            return (e.KeyModifiers & ~KeyModifiers.Shift) == KeyModifiers.Control
                ? new KeyStroke(StrokeKey.Tab, shift)
                : null;
        }
        // Elsewhere Ctrl and Alt are the keys of AltGr, which types characters.
        var option = mac && e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        var others = e.KeyModifiers & ~KeyModifiers.Shift;
        if ((option ? others & ~KeyModifiers.Alt : others) != Command)
        {
            return null;
        }
        return Plain(e, shift) is { } stroke ? stroke with { Option = option } : null;
    }

    private static KeyStroke? Plain(KeyEventArgs e, bool shift) =>
        Letter(e) switch
        {
            Key.B => new KeyStroke(StrokeKey.B, shift),
            Key.C => new KeyStroke(StrokeKey.C, shift),
            Key.F => new KeyStroke(StrokeKey.F, shift),
            Key.L => new KeyStroke(StrokeKey.L, shift),
            Key.O => new KeyStroke(StrokeKey.O, shift),
            Key.Q => new KeyStroke(StrokeKey.Q, shift),
            Key.U => new KeyStroke(StrokeKey.U, shift),
            Key.W => new KeyStroke(StrokeKey.W, shift),
            Key.OemComma => new KeyStroke(StrokeKey.Comma, shift),
            Key.PageDown => new KeyStroke(StrokeKey.PageDown, shift),
            Key.PageUp => new KeyStroke(StrokeKey.PageUp, shift),
            _ => null,
        };

    /// <summary>
    /// Returns the letter key; on a layout of another script, the one in its place on a US keyboard. A key
    /// that types nothing is itself.
    /// </summary>
    private static Key Letter(KeyEventArgs e) =>
        e.Key is (>= Key.A and <= Key.Z) or Key.PageDown or Key.PageUp
        || e.KeySymbol is [> ' ' and < '\u007f']
            ? e.Key
            : e.PhysicalKey.ToQwertyKey();
}
