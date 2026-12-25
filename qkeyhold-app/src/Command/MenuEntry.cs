using QKeyhold.App.I18n;

namespace QKeyhold.App.Command;

/// <summary>How a menu item shows its state.</summary>
public enum MenuMark
{
    /// <summary>No state.</summary>
    None,

    /// <summary>On or off.</summary>
    Check,

    /// <summary>One of a group.</summary>
    Radio,
}

/// <summary>An entry of a menu.</summary>
public abstract record MenuEntry;

/// <summary>A line between groups of items.</summary>
public sealed record MenuSeparator : MenuEntry;

/// <summary>An item that runs a command.</summary>
/// <param name="Command">The command.</param>
/// <param name="Text">The label; <c>_</c> marks the access key.</param>
/// <param name="Mark">How the item shows its state.</param>
public sealed record MenuCommand(CommandId Command, UiText Text, MenuMark Mark = MenuMark.None)
    : MenuEntry;

/// <summary>A menu, or a submenu inside one.</summary>
/// <param name="Text">The label; <c>_</c> marks the access key.</param>
/// <param name="Entries">The entries, in order.</param>
public sealed record MenuGroup(UiText Text, IReadOnlyList<MenuEntry> Entries) : MenuEntry;
