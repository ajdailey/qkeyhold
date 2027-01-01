using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using QKeyhold.App.Command;
using QKeyhold.App.I18n;

namespace QKeyhold.Ui.Platform;

/// <summary>
/// macOS: the system menu bar. About and Preferences are in the application menu, <see cref="MacApplicationMenu"/>.
/// </summary>
internal sealed class MacMenuBar : MenuBar
{
    private readonly Dictionary<CommandId, NativeMenuItem> _items = [];

    /// <inheritdoc/>
    internal override void Attach(
        Window window,
        Decorator host,
        Keymap keymap,
        Action<CommandId> choose
    )
    {
        var bar = new NativeMenu();
        foreach (var group in MenuTable.Menus(applicationMenu: true))
        {
            bar.Items.Add(Build(group, keymap, choose));
        }
        // Left of Help, the last one.
        bar.Items.Insert(bar.Items.Count - 1, MacWindowMenu.Create(window));
        NativeMenu.SetMenu(window, bar);
        MacApplicationMenu.SetAbout(
            Application.Current!,
            Build(new MenuCommand(CommandId.About, UiText.CommandAbout), keymap, choose),
            new NativeMenuItemSeparator(),
            Build(new MenuCommand(CommandId.Preferences, UiText.CommandPreferences), keymap, choose)
        );
    }

    /// <inheritdoc/>
    internal override void SetMark(CommandId command, bool marked) =>
        _items[command].IsChecked = marked;

    /// <inheritdoc/>
    internal override void SetEnabled(CommandId command, bool enabled) =>
        _items[command].IsEnabled = enabled;

    /// <inheritdoc/>
    internal override bool IsEnabled(CommandId command) => _items[command].IsEnabled;

    /// <summary>
    /// Returns the item's shortcut. The view gets a key before the menu does, so the shortcut runs
    /// the command once, from the window.
    /// </summary>
    internal static KeyGesture? Gesture(KeyStroke? stroke)
    {
        if (stroke is not { } keys)
        {
            return null;
        }
        var key = keys.Key switch
        {
            StrokeKey.B => Key.B,
            StrokeKey.C => Key.C,
            StrokeKey.Comma => Key.OemComma,
            StrokeKey.F => Key.F,
            StrokeKey.L => Key.L,
            StrokeKey.O => Key.O,
            StrokeKey.Q => Key.Q,
            StrokeKey.Tab => Key.Tab,
            StrokeKey.U => Key.U,
            StrokeKey.W => Key.W,
            StrokeKey.PageDown => Key.PageDown,
            StrokeKey.PageUp => Key.PageUp,
            _ => throw new ArgumentOutOfRangeException(nameof(stroke)),
        };
        return new KeyGesture(
            key,
            (keys.Key == StrokeKey.Tab ? KeyModifiers.Control : KeyModifiers.Meta)
                | (keys.Shift ? KeyModifiers.Shift : KeyModifiers.None)
                | (keys.Option ? KeyModifiers.Alt : KeyModifiers.None)
        );
    }

    /// <summary>macOS has no access keys, so their <c>_</c> goes.</summary>
    private static string Label(UiText text) => Mnemonics.Plain(Messages.Get(text));

    private NativeMenuItemBase Build(MenuEntry entry, Keymap keymap, Action<CommandId> choose)
    {
        switch (entry)
        {
            case MenuGroup group:
                var menu = new NativeMenu();
                foreach (var child in group.Entries)
                {
                    menu.Items.Add(Build(child, keymap, choose));
                }
                return new NativeMenuItem(Label(group.Text)) { Menu = menu };
            case MenuCommand command:
                return Build(command, keymap, choose);
            default:
                return new NativeMenuItemSeparator();
        }
    }

    private NativeMenuItem Build(MenuCommand command, Keymap keymap, Action<CommandId> choose)
    {
        var item = new NativeMenuItem(Label(command.Text))
        {
            Gesture = Gesture(keymap.Accelerator(command.Command)),
            ToggleType = command.Mark switch
            {
                MenuMark.Check => MenuItemToggleType.CheckBox,
                MenuMark.Radio => MenuItemToggleType.Radio,
                _ => MenuItemToggleType.None,
            },
        };
        item.Click += (_, _) => choose(command.Command);
        _items.Add(command.Command, item);
        return item;
    }
}
