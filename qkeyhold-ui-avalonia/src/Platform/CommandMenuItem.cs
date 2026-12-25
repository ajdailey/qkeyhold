using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using QKeyhold.App.Command;
using QKeyhold.App.I18n;

namespace QKeyhold.Ui.Platform;

/// <summary>
/// A menu item that shows its shortcut as <see cref="Keymap"/> names it. The toolkit's own names
/// differ, and it knows none for a key on the keypad.
/// </summary>
internal sealed class CommandMenuItem : MenuItem
{
    /// <summary>Creates the item of a command.</summary>
    /// <param name="command">The command.</param>
    /// <param name="keymap">The shortcuts.</param>
    /// <param name="choose">Called when the user chooses the item.</param>
    internal CommandMenuItem(MenuCommand command, Keymap keymap, Action<CommandId> choose)
    {
        Keys = keymap.MenuText(command.Command);
        Id = command.Command;
        Header = Messages.Get(command.Text);
        ToggleType = command.Mark switch
        {
            MenuMark.Check => MenuItemToggleType.CheckBox,
            MenuMark.Radio => MenuItemToggleType.Radio,
            _ => MenuItemToggleType.None,
        };
        Click += (_, _) => choose(command.Command);
    }

    /// <summary>The command.</summary>
    internal CommandId Id { get; }

    /// <summary>The shortcut shown; empty without one.</summary>
    internal string Keys { get; }

    /// <inheritdoc/>
    protected override Type StyleKeyOverride => typeof(MenuItem);

    /// <inheritdoc/>
    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (e.NameScope.Find<TextBlock>("PART_InputGestureText") is { } text)
        {
            text.Text = Keys;
        }
    }
}
