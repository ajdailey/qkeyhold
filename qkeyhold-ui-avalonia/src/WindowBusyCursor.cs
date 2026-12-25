using System.Diagnostics.CodeAnalysis;
using Avalonia.Controls;
using Avalonia.Input;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Ui;

/// <summary>
/// The busy cursor of a main window and the windows it owns. A control with its own cursor keeps
/// it.
/// </summary>
/// <param name="window">The main window.</param>
/// <param name="shape">The platform's busy cursor.</param>
[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "The cursor lives as long as the main window, which ends the program."
)]
internal sealed class WindowBusyCursor(Window window, BusyCursor shape)
{
    private readonly Cursor _cursor = new(
        shape == BusyCursor.Wait ? StandardCursorType.Wait : StandardCursorType.AppStarting
    );

    private bool _busy;

    /// <summary>Shows or clears the cursor.</summary>
    /// <param name="busy">True to show it.</param>
    internal void Set(bool busy)
    {
        _busy = busy;
        foreach (var each in window.OwnedWindows.Prepend(window))
        {
            Apply(each);
        }
    }

    /// <summary>Gives a window about to open the current cursor.</summary>
    /// <param name="owned">The window.</param>
    internal void Apply(Window owned) => owned.Cursor = _busy ? _cursor : null;
}
