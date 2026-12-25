using Avalonia.Controls;
using QKeyhold.App.I18n;

namespace QKeyhold.Ui;

/// <summary>Read-only text with a Copy button: the log, the command-line options, licenses.</summary>
public sealed partial class TextWindow : Window
{
    /// <summary>Creates the window without text, for the designer.</summary>
    public TextWindow()
        : this("", "", atEnd: false, _ => { }) { }

    /// <summary>Creates the window; the caller shows it.</summary>
    /// <param name="title">The window's title.</param>
    /// <param name="text">The text.</param>
    /// <param name="atEnd">True to show the end of the text first.</param>
    /// <param name="copy">Puts text on the clipboard.</param>
    public TextWindow(string title, string text, bool atEnd, Action<string> copy)
    {
        InitializeComponent();
        Title = title;
        Body.Text = text;
        CopyButton.Content = Messages.Get(UiText.ButtonCopy);
        CloseButton.Content = Messages.Get(UiText.ButtonClose);
        CopyButton.Click += (_, _) => copy(text);
        CloseButton.Click += (_, _) => Close();
        if (atEnd)
        {
            Opened += (_, _) => Body.CaretIndex = text.Length;
        }
    }
}
