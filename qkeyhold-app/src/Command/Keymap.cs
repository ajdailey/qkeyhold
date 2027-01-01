namespace QKeyhold.App.Command;

/// <summary>
/// The one table of shortcuts: the menus show it and the window runs commands from it.
/// </summary>
public sealed class Keymap
{
    private readonly bool _mac;

    private Keymap(bool mac, IReadOnlyList<Binding> bindings)
    {
        _mac = mac;
        Bindings = bindings;
    }

    /// <summary>The bindings, in menu order.</summary>
    public IReadOnlyList<Binding> Bindings { get; }

    /// <summary>Returns the default bindings of a platform.</summary>
    /// <param name="mac">True for macOS, where the system supplies Quit's key.</param>
    public static Keymap Defaults(bool mac)
    {
        Binding[] bindings =
        [
            new(CommandId.Open, new KeyStroke(StrokeKey.O)),
            new(CommandId.CloseTab, new KeyStroke(StrokeKey.W)),
            new(CommandId.Lock, new KeyStroke(StrokeKey.L)),
            new(CommandId.LockAll, new KeyStroke(StrokeKey.L, Shift: true)),
            new(CommandId.Exit, new KeyStroke(StrokeKey.Q)),
            new(CommandId.NextTab, new KeyStroke(StrokeKey.PageDown)),
            new(CommandId.PreviousTab, new KeyStroke(StrokeKey.PageUp)),
        ];
        return new Keymap(
            mac,
            [.. bindings.Where(binding => !mac || binding.Command != CommandId.Exit)]
        );
    }

    /// <summary>Returns the stroke a menu item shows: the command's first, or null.</summary>
    /// <param name="command">The command.</param>
    public KeyStroke? Accelerator(CommandId command) =>
        Bindings.FirstOrDefault(binding => binding.Command == command)?.Stroke;

    /// <summary>Returns the names of a command's first keys; empty when it has none.</summary>
    /// <param name="command">The command.</param>
    public string MenuText(CommandId command) => Accelerator(command)?.Text(_mac) ?? "";

    /// <summary>Returns the command a stroke runs, or null.</summary>
    /// <param name="stroke">The stroke.</param>
    public CommandId? Find(KeyStroke stroke) =>
        Bindings.FirstOrDefault(binding => binding.Stroke == stroke)?.Command;
}
