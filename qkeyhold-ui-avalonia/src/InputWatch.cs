using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace QKeyhold.Ui;

/// <summary>
/// Tells a main window of each key, each move of the mouse to another place, each button and wheel in it, its
/// dialogs, menus and tooltips before anything else sees them. Input that is refused has no effect.
/// </summary>
internal static class InputWatch
{
    /// <summary>True from a refused key until it goes up or other input comes: its text comes in an event of its own.</summary>
    private static bool _isRefused;

    /// <summary>Starts it for all windows. Call it once, before every other class handler for input.</summary>
    internal static void Register()
    {
        Listen(InputElement.KeyDownEvent);
        Listen(InputElement.PointerPressedEvent);
        Listen(InputElement.PointerMovedEvent);
        Listen(InputElement.PointerWheelChangedEvent);
        InputElement.KeyUpEvent.AddClassHandler<TopLevel>(
            (_, _) => _isRefused = false,
            RoutingStrategies.Tunnel
        );
        InputElement.TextInputEvent.AddClassHandler<TopLevel>(
            (_, e) => e.Handled |= _isRefused,
            RoutingStrategies.Tunnel
        );
    }

    private static void Listen<T>(RoutedEvent<T> input)
        where T : RoutedEventArgs =>
        input.AddClassHandler<TopLevel>(
            (root, e) =>
            {
                if (
                    MainWindowOf(root) is not { } window
                    || (e is PointerEventArgs at && IsStill(at, root, window))
                )
                {
                    return;
                }
                var note = new CancelEventArgs();
                window.NoteInput(note);
                e.Handled |= note.Cancel;
                _isRefused = note.Cancel && e is KeyEventArgs;
            },
            RoutingStrategies.Tunnel
        );

    /// <summary>
    /// Whether the pointer only tells again where it is on the screen, as the systems let it do when a window
    /// opens, closes or moves under it. That is no use. The first place tells nothing either.
    /// </summary>
    private static bool IsStill(PointerEventArgs e, TopLevel root, MainWindow window)
    {
        var place = root.PointToScreen(e.GetPosition(root));
        var before = window.PointerPlace;
        window.PointerPlace = place;
        return e.RoutedEvent == InputElement.PointerMovedEvent && (before ?? place) == place;
    }

    /// <summary>The main window that a window, menu or tooltip belongs to, or null.</summary>
    internal static MainWindow? MainWindowOf(TopLevel? root)
    {
        while (root is not (null or MainWindow))
        {
            root = root switch
            {
                PopupRoot popup => popup.ParentTopLevel,
                WindowBase window => window.Owner,
                _ => null,
            };
        }
        return root as MainWindow;
    }
}
