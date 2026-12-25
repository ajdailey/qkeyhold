namespace QKeyhold.App.Command;

/// <summary>
/// The keys of the shortcuts. A key that types is named by the character it types, whatever its
/// place on the keyboard.
/// </summary>
public enum StrokeKey
{
    /// <summary>The letter Q.</summary>
    Q,
}

/// <summary>A key pressed with Cmd on macOS and with Ctrl elsewhere.</summary>
/// <param name="Key">The key.</param>
/// <param name="Shift">True with Shift.</param>
public readonly record struct KeyStroke(StrokeKey Key, bool Shift = false)
{
    /// <summary>Names the keys, for example <c>Ctrl+Q</c>.</summary>
    /// <param name="mac">True for macOS names.</param>
    public string Text(bool mac) => (mac ? "Cmd+" : "Ctrl+") + (Shift ? "Shift+" : "") + Key;
}

/// <summary>A key stroke and the command it runs.</summary>
/// <param name="Command">The command.</param>
/// <param name="Stroke">The keys.</param>
public sealed record Binding(CommandId Command, KeyStroke Stroke);
