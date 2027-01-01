using Avalonia.Controls;
using QKeyhold.App.Command;
using QKeyhold.App.I18n;

namespace QKeyhold.Ui.Platform;

/// <summary>Windows and Linux: a menu bar at the top of the window.</summary>
internal sealed class WindowMenuBar : MenuBar
{
    private readonly Dictionary<CommandId, CommandMenuItem> _items = [];
    private readonly Menu _menu = new();

    /// <inheritdoc/>
    internal override void Attach(
        Window window,
        Decorator host,
        Keymap keymap,
        Action<CommandId> choose
    )
    {
        foreach (var group in MenuTable.Menus(applicationMenu: false))
        {
            _menu.Items.Add(Build(group, keymap, choose));
        }
        host.Child = _menu;
    }

    /// <inheritdoc/>
    internal override void SetMark(CommandId command, bool marked) =>
        _items[command].IsChecked = marked;

    /// <inheritdoc/>
    internal override void SetEnabled(CommandId command, bool enabled) =>
        _items[command].IsEnabled = enabled;

    /// <inheritdoc/>
    internal override bool IsEnabled(CommandId command) => _items[command].IsEnabled;

    /// <summary>Returns the item of a command.</summary>
    /// <param name="command">The command.</param>
    internal CommandMenuItem Item(CommandId command) => _items[command];

    private Control Build(MenuEntry entry, Keymap keymap, Action<CommandId> choose)
    {
        switch (entry)
        {
            case MenuGroup group:
                var parent = new MenuItem { Header = Messages.Get(group.Text) };
                foreach (var child in group.Entries)
                {
                    parent.Items.Add(Build(child, keymap, choose));
                }
                return parent;
            case MenuCommand command:
                var item = new CommandMenuItem(command, keymap, choose);
                _items.Add(command.Command, item);
                return item;
            default:
                return new Separator();
        }
    }
}
