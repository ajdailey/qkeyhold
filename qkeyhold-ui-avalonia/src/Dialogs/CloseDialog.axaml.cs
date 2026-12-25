using Avalonia.Controls;
using QKeyhold.App.I18n;

namespace QKeyhold.Ui.Dialogs;

/// <summary>Asks before the window closes. Enter and Escape keep it open.</summary>
internal sealed partial class CloseDialog : Window
{
    /// <summary>Creates the dialog without a question, for the designer.</summary>
    public CloseDialog()
        : this("", _ => { }) { }

    /// <summary>Creates the dialog; the caller shows it.</summary>
    /// <param name="text">The question.</param>
    /// <param name="answered">Called once the dialog has closed, with true to close.</param>
    internal CloseDialog(string text, Action<bool> answered)
    {
        InitializeComponent();
        Title = Messages.Get(UiText.CloseWindowTitle);
        QuestionText.Text = text;
        CloseButton.Content = Messages.Get(UiText.ButtonCloseWindow);
        CancelButton.Content = Messages.Get(UiText.ButtonCancel);
        var close = false;
        CloseButton.Click += (_, _) =>
        {
            close = true;
            Close();
        };
        CancelButton.Click += (_, _) => Close();
        Opened += (_, _) => CancelButton.Focus();
        Closed += (_, _) => answered(close);
    }
}
