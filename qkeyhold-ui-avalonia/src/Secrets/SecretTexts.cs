namespace QKeyhold.Ui.Secrets;

/// <summary>The words of a <see cref="SecretField"/>, in the user's language.</summary>
/// <param name="Switch">The name of the switch that shows the text.</param>
/// <param name="Paste">The Paste item of the context menu.</param>
/// <param name="Shown">What a screen reader says while the text shows.</param>
/// <param name="CapsLock">What a screen reader says while Caps Lock is on.</param>
internal sealed record SecretTexts(string Switch, string Paste, string Shown, string CapsLock)
{
    /// <summary>What a screen reader says about the state of the field, or null.</summary>
    /// <param name="shown">Whether the text shows.</param>
    /// <param name="capsLock">Whether Caps Lock is on.</param>
    internal string? State(bool shown, bool capsLock) =>
        (shown, capsLock) switch
        {
            (true, true) => $"{Shown} {CapsLock}",
            (true, false) => Shown,
            (false, true) => CapsLock,
            _ => null,
        };
}
