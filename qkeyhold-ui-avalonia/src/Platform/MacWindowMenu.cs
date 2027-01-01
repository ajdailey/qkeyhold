using Avalonia.Controls;
using Avalonia.Input;
using QKeyhold.App.I18n;

namespace QKeyhold.Ui.Platform;

/// <summary>macOS: the Window menu, which every program has there.</summary>
internal static class MacWindowMenu
{
    /// <summary>Creates the menu of a window.</summary>
    /// <param name="window">The window to minimize and to zoom.</param>
    internal static NativeMenuItem Create(Window window)
    {
        var minimize = Item(UiText.MacMinimize, () => window.WindowState = WindowState.Minimized);
        minimize.Gesture = new KeyGesture(Key.M, KeyModifiers.Meta);
        var zoom = Item(UiText.MacZoom, () =>
            window.WindowState =
                window.WindowState == WindowState.Maximized
                    ? WindowState.Normal
                    : WindowState.Maximized
        );
        window.PropertyChanged += (_, change) =>
        {
            if (change.Property == Window.WindowStateProperty)
            {
                // As the system has it.
                minimize.IsEnabled = zoom.IsEnabled = window.WindowState != WindowState.FullScreen;
            }
        };
        return new NativeMenuItem(Messages.Get(UiText.MacWindow))
        {
            Menu =
            [
                minimize,
                zoom,
                new NativeMenuItemSeparator(),
                Item(UiText.MacAllToFront, () => BringToFront(window)),
            ],
        };
    }

    /// <summary>Brings a window and those it owns in front of other programs, in the order they have.</summary>
    private static void BringToFront(Window window)
    {
        Window[] all = [.. Family(window).Where(each => each.WindowState != WindowState.Minimized)];
        Window.SortWindowsByZOrder(all);
        foreach (var each in all)
        {
            each.Activate();
        }
    }

    private static IEnumerable<Window> Family(Window window) =>
        window.OwnedWindows.SelectMany(Family).Prepend(window).Where(each => each.IsVisible);

    private static NativeMenuItem Item(UiText text, Action run)
    {
        var item = new NativeMenuItem(Messages.Get(text));
        item.Click += (_, _) => run();
        return item;
    }
}
