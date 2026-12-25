using Avalonia.Controls;
using QKeyhold.App.I18n;

namespace QKeyhold.Ui.Dialogs;

/// <summary>A message without a main window, such as that the program cannot start.</summary>
public sealed partial class MessageWindow : Window
{
    /// <summary>Creates the window without a message, for the designer.</summary>
    public MessageWindow()
        : this("", "") { }

    /// <summary>Creates the window; the caller shows it.</summary>
    /// <param name="title">The window's title.</param>
    /// <param name="text">The message.</param>
    public MessageWindow(string title, string text)
    {
        InitializeComponent();
        Title = title;
        Body.Text = text;
        CloseButton.Content = Messages.Get(UiText.ButtonClose);
        CloseButton.Click += (_, _) => Close();
        Opened += (_, _) => CloseButton.Focus();
    }
}
