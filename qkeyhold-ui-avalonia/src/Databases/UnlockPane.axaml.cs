using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Core.Security;
using QKeyhold.Ui.Dialogs;

namespace QKeyhold.Ui.Databases;

/// <summary>The form that unlocks a database. It owns the field for the password.</summary>
internal sealed partial class UnlockPane : UserControl
{
    private readonly AnswerField _password = new(
        Messages.Get(UiText.UnlockPassword),
        UiText.UnlockPasswordLost
    );

    /// <summary>True when the form goes out as soon as a paste ends.</summary>
    private bool _requestWaits;

    /// <summary>Creates an empty form.</summary>
    public UnlockPane()
    {
        InitializeComponent();
        PasswordLabel.Content = Messages.Get(UiText.UnlockPassword);
        PasswordLabel.Target = _password.Box;
        PasswordHost.Child = _password.View;
        KeyFileLabel.Text = Messages.Get(UiText.UnlockKeyFile);
        ChooseButton.Content = Messages.Get(UiText.ButtonChooseKeyFile);
        RemoveButton.Content = Messages.Get(UiText.ButtonRemoveKeyFile);
        WorkingText.Text = Messages.Get(UiText.UnlockWorking);
        CancelButton.Content = Messages.Get(UiText.ButtonCancel);
        UnlockButton.Content = Messages.Get(UiText.ButtonUnlock);
        AutomationProperties.SetName(Progress, WorkingText.Text);
        ChooseButton.Click += (_, _) => KeyFileRequested?.Invoke();
        RemoveButton.Click += (_, _) => KeyFileRemoved?.Invoke();
        CancelButton.Click += (_, _) => Canceled?.Invoke();
        UnlockButton.Click += (_, _) => Request();
        _password.Box.PasteEnded += (_, e) => EndPaste(e.Taken);
        _password.Box.UserEdited += (_, _) => _requestWaits = false;
    }

    /// <summary>Raised when the user sends the form, with a text that is complete.</summary>
    internal event Action? Requested;

    /// <summary>Raised when the user cancels the opening.</summary>
    internal event Action? Canceled;

    /// <summary>Raised when the user wants to choose a key file.</summary>
    internal event Action? KeyFileRequested;

    /// <summary>Raised when the user removes the key file.</summary>
    internal event Action? KeyFileRemoved;

    /// <summary>The field for the password.</summary>
    internal AnswerField Password => _password;

    /// <summary>Shows a form. What was typed stays.</summary>
    /// <param name="form">What to show.</param>
    internal void Show(UnlockForm form)
    {
        TitleText.Text = form.Title;
        AutomationProperties.SetName(this, form.Title);
        FolderText.Text = Messages.Format(UiText.UnlockFolder, form.Folder);
        FailureBox.IsVisible = form.Failure is not null;
        FailureText.Text = form.Failure;
        KeyFileText.Text = form.KeyFile ?? Messages.Get(UiText.UnlockNoKeyFile);
        KeyFileText.Classes.Set("secondary", form.KeyFile is null);
        AutomationProperties.SetHelpText(
            ChooseButton,
            $"{Messages.Get(UiText.UnlockKeyFile)}: {KeyFileText.Text}"
        );
        RemoveButton.IsVisible = form.KeyFile is not null;
        foreach (var control in new InputElement[] { _password.Box, ChooseButton, RemoveButton })
        {
            control.IsEnabled = !form.IsWorking;
        }
        WorkingPart.IsVisible = form.IsWorking;
        // The line moves only while it shows: an animation costs time also when hidden.
        Progress.IsIndeterminate = form.IsWorking;
        UnlockButton.IsVisible = !form.IsWorking;
    }

    /// <summary>Gives the focus to the field, or to Cancel while the database opens.</summary>
    internal void TakeFocus() =>
        (WorkingPart.IsVisible ? (InputElement)CancelButton : _password.Box).Focus();

    /// <summary>Hands over what was typed and clears the field.</summary>
    internal SecretText Take()
    {
        _requestWaits = false;
        return _password.Box.Take();
    }

    /// <summary>Clears the field and ends the wait for a paste.</summary>
    internal void Clear()
    {
        _requestWaits = false;
        _password.Box.Clear();
    }

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // The field has cleared itself when the user left the tab, and the user has to learn of it.
        _password.TellLoss();
        _requestWaits = false;
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // A focused button has taken Enter itself.
        if (e.Handled || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }
        if (e.Key == Key.Enter && !WorkingPart.IsVisible)
        {
            e.Handled = true;
            Request();
        }
        else if (e.Key == Key.Escape && WorkingPart.IsVisible)
        {
            e.Handled = true;
            Canceled?.Invoke();
        }
    }

    /// <summary>Sends the form, or waits for a paste so that no half of a password goes out.</summary>
    private void Request()
    {
        _requestWaits = _password.Box.IsPasting;
        if (!_requestWaits)
        {
            Requested?.Invoke();
        }
    }

    /// <summary>After a paste that brought nothing the user decides again.</summary>
    private void EndPaste(bool taken)
    {
        _requestWaits &= taken;
        if (_requestWaits)
        {
            Request();
        }
    }
}
