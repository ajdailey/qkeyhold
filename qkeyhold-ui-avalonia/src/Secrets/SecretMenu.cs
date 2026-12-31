using Avalonia.Controls;

namespace QKeyhold.Ui.Secrets;

/// <summary>The context menu of a field. It has Paste alone, as a secret is not copied.</summary>
internal sealed class SecretMenu : MenuFlyout
{
    private readonly MenuItem _paste = new();

    /// <summary>Creates the menu.</summary>
    /// <param name="paste">Pastes the clipboard.</param>
    internal SecretMenu(Action paste)
    {
        _paste.Click += (_, _) => paste();
        Items.Add(_paste);
    }

    /// <summary>The name of the Paste item.</summary>
    internal string? PasteName
    {
        set => _paste.Header = value;
    }
}
