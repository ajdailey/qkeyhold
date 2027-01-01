using Avalonia.Controls;

namespace QKeyhold.Ui.Dialogs;

/// <summary>Opens every window that blocks its owner; an architecture rule allows no other place.</summary>
internal static class Modal
{
    /// <summary>
    /// Opens a window without a Minimize button. Minimized, it would leave its owner blocked with nothing that says why.
    /// </summary>
    /// <param name="dialog">The window.</param>
    /// <param name="owner">The window it blocks.</param>
    /// <returns>Completes when it has closed.</returns>
    internal static Task Open(Window dialog, Window owner)
    {
        dialog.CanMinimize = false;
        return dialog.ShowDialog(owner);
    }
}
