using Avalonia.Controls;
using QKeyhold.App.Command;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Ui.Platform;

/// <summary>
/// Shows <see cref="MenuTable"/> where the platform has its menus: in the window, or in the macOS
/// menu bar and application menu.
/// </summary>
internal abstract class MenuBar
{
    /// <summary>Creates the menu bar for a platform.</summary>
    /// <param name="os">The platform's values.</param>
    internal static MenuBar Create(OsTraits os) =>
        os.HasApplicationMenu ? new MacMenuBar() : new WindowMenuBar();

    /// <summary>Builds the menus. Call once.</summary>
    /// <param name="window">The main window.</param>
    /// <param name="host">The place for a menu inside the window.</param>
    /// <param name="keymap">The shortcuts to show.</param>
    /// <param name="choose">Called when the user chooses an item.</param>
    internal abstract void Attach(
        Window window,
        Decorator host,
        Keymap keymap,
        Action<CommandId> choose
    );

    /// <summary>Sets or clears an item's mark.</summary>
    /// <param name="command">The item's command.</param>
    /// <param name="marked">True to set it.</param>
    internal abstract void SetMark(CommandId command, bool marked);

    /// <summary>Enables an item or disables it.</summary>
    /// <param name="command">The item's command.</param>
    /// <param name="enabled">True to enable it.</param>
    internal abstract void SetEnabled(CommandId command, bool enabled);

    /// <summary>Returns whether an item is enabled.</summary>
    /// <param name="command">The item's command.</param>
    internal abstract bool IsEnabled(CommandId command);
}
