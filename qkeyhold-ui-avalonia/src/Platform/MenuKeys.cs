using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using QKeyhold.App.I18n;

namespace QKeyhold.Ui.Platform;

/// <summary>
/// Gives the keys to the menu that is open, and to nothing behind it. A letter chooses the item with that access key
/// in the innermost open menu, and does nothing without one.
/// </summary>
/// <remarks>
/// The focus stays on the menu bar when the mouse opens a menu. The toolkit then looks for the letter among the
/// controls of the window, which the items of the open menu are not.
/// </remarks>
internal static class MenuKeys
{
    /// <summary>The menu that was opened last over a window.</summary>
    private static readonly AttachedProperty<MenuBase?> _menu = AvaloniaProperty.RegisterAttached<
        Window,
        MenuBase?
    >("Menu", typeof(MenuKeys));

    /// <summary>The key that chose an item, until it goes up. Its repeats would go to what the menu was over.</summary>
    private static PhysicalKey _held;

    /// <summary>
    /// Starts it for all windows. Call it once, before other class handlers for keys, which then see no key of a
    /// menu.
    /// </summary>
    internal static void Register()
    {
        MenuBase.IsOpenProperty.Changed.AddClassHandler<MenuBase>((menu, _) => Follow(menu));
        Listen<Window>(window => window.GetValue(_menu));
        // The keys of a context menu do not pass the window.
        Listen<ContextMenu>(menu => menu);
        InputElement.TextInputEvent.AddClassHandler<Window>(
            (window, e) => e.Handled |= window.GetValue(_menu) is { IsOpen: true },
            RoutingStrategies.Tunnel
        );
        // The key can go up in another program.
        WindowBase.IsActiveProperty.Changed.AddClassHandler<Window>((_, _) => _held = default);
    }

    private static void Listen<T>(Func<T, MenuBase?> menu)
        where T : InputElement
    {
        InputElement.KeyDownEvent.AddClassHandler<T>(
            (target, e) => Down(menu(target), e),
            RoutingStrategies.Tunnel
        );
        InputElement.KeyUpEvent.AddClassHandler<T>(
            (_, e) => _held = e.PhysicalKey == _held ? default : _held,
            RoutingStrategies.Tunnel
        );
    }

    private static void Follow(MenuBase menu)
    {
        if (menu.IsOpen)
        {
            menu.FindLogicalAncestorOfType<Window>()?.SetValue(_menu, menu);
        }
    }

    private static void Down(MenuBase? menu, KeyEventArgs e)
    {
        if (_held != default && e.PhysicalKey == _held)
        {
            e.Handled = true;
            return;
        }
        _held = default;
        if (menu is not { IsOpen: true })
        {
            return;
        }
        if (e.Key is Key.LeftAlt or Key.RightAlt)
        {
            Alt(menu, e);
            return;
        }
        var hasFocus =
            e.Source is ILogical focused && (focused == menu || menu.IsLogicalAncestorOf(focused));
        if (hasFocus && e.Key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Escape)
        {
            return;
        }
        if (hasFocus && e.Key == Key.Enter)
        {
            _held = e.PhysicalKey;
            return;
        }
        e.Handled = true;
        if (e.Key == Key.Escape)
        {
            menu.Close();
        }
        else if (Letter(e) is { } letter && Choose(menu, letter))
        {
            _held = e.PhysicalKey;
        }
    }

    /// <summary>
    /// Lets Alt close the menu bar. The toolkit does that only for a key from its window, and an open menu is a window
    /// of its own.
    /// </summary>
    private static void Alt(MenuBase menu, KeyEventArgs e)
    {
        if (
            menu is Menu
            && e.Source is Visual focused
            && TopLevel.GetTopLevel(focused) != TopLevel.GetTopLevel(menu)
        )
        {
            e.Handled = true;
            menu.RaiseEvent(
                new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = e.Key,
                    PhysicalKey = e.PhysicalKey,
                    KeyModifiers = e.KeyModifiers,
                }
            );
        }
    }

    /// <summary>Chooses an item; with several of the letter, selects the next one.</summary>
    private static bool Choose(MenuBase menu, char letter)
    {
        ItemsControl level = menu;
        while (Items(level).FirstOrDefault(item => item.IsSubMenuOpen) is { } open)
        {
            level = open;
        }
        var found = Items(level)
            .Where(item =>
                item is { IsEffectivelyEnabled: true, IsVisible: true, Header: string label }
                && Mnemonics.Key(label) == letter
            )
            .ToList();
        if (found.Count == 0)
        {
            return false;
        }
        var next = found[(found.FindIndex(item => item.IsSelected) + 1) % found.Count];
        next.Focus(NavigationMethod.Directional);
        if (found.Count == 1)
        {
            // The toolkit then opens a submenu, or sets the mark, runs the item and closes the menu.
            next.RaiseEvent(
                new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter }
            );
        }
        return true;
    }

    private static IEnumerable<MenuItem> Items(ItemsControl level) =>
        level.GetLogicalChildren().OfType<MenuItem>();

    /// <summary>
    /// Returns the letter or digit of a key; on a layout of another script, the one in its place on a US keyboard.
    /// </summary>
    private static char? Letter(KeyEventArgs e)
    {
        if ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0)
        {
            return null;
        }
        var typed = e.KeySymbol is [< '\u0080'] ? e.KeySymbol : e.PhysicalKey.ToQwertyKeySymbol();
        return typed is [var letter] && char.IsAsciiLetterOrDigit(letter)
            ? char.ToUpperInvariant(letter)
            : null;
    }
}
