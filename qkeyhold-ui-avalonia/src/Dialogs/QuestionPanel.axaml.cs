using System.Runtime.ExceptionServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Core.Security;

namespace QKeyhold.Ui.Dialogs;

/// <summary>
/// A question over a part of the window. Enter takes the default button and Escape declines. What
/// was typed leaves the fields with the answer.
/// </summary>
internal sealed partial class QuestionPanel : UserControl
{
    private readonly List<AnswerField> _fields = [];
    private readonly Action<IReadOnlyList<SecretText>?>? _answered;
    private readonly bool _declineIsDefault;

    /// <summary>True when the answer goes out as soon as a paste ends.</summary>
    private bool _acceptWaits;

    /// <summary>Creates a panel without a question, for the designer.</summary>
    public QuestionPanel() => InitializeComponent();

    /// <summary>Creates a panel.</summary>
    /// <param name="form">The question.</param>
    /// <param name="answered">
    /// Takes the answers and disposes them, or null. When it fails, the panel disposes them.
    /// </param>
    internal QuestionPanel(QuestionForm form, Action<IReadOnlyList<SecretText>?> answered)
        : this()
    {
        _answered = answered;
        _declineIsDefault = form.DeclineIsDefault;
        TitleText.Text = form.Title;
        AutomationProperties.SetName(this, form.Title);
        Set(BodyText, form.Text);
        Set(QuoteLabel, form.QuoteLabel);
        Set(QuoteText, form.Quote);
        QuoteLabel.IsVisible &= form.Quote is not null;
        QuoteBox.IsVisible = form.Quote is not null;
        Set(HintText, form.Hint);
        foreach (var field in form.Fields)
        {
            Add(field);
        }
        AcceptButton.Content = Messages.Get(form.Accept);
        DeclineButton.Content = Messages.Get(form.Decline);
        (_declineIsDefault ? DeclineButton : AcceptButton).Classes.Add("accent");
        AcceptButton.Click += (_, _) => Accept();
        DeclineButton.Click += (_, _) => Answer(null);
    }

    /// <summary>The fields.</summary>
    internal IReadOnlyList<AnswerField> Fields => _fields;

    /// <summary>The first field, or the default button.</summary>
    internal Control First =>
        _fields.Count > 0 ? _fields[0].Box
        : _declineIsDefault ? DeclineButton
        : AcceptButton;

    /// <summary>
    /// Empties every field and ends the wait of <see cref="Accept"/>. A lock calls it before it removes
    /// the panel. The first failure of a handler is passed on at the end.
    /// </summary>
    internal void Clear() => Clear(null);

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        InputWatch.MainWindowOf(TopLevel.GetTopLevel(this))?.HideShown();
        // The fields clear themselves when they leave a window. The user has to learn that they did.
        _acceptWaits = false;
        _fields.ForEach(field => field.TellLoss());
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
        if (e.Key == Key.Escape || (e.Key == Key.Enter && _declineIsDefault))
        {
            e.Handled = true;
            Answer(null);
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Accept();
        }
    }

    private static void Set(TextBlock block, string? text)
    {
        block.Text = text;
        block.IsVisible = text is not null;
    }

    private void Add(string label)
    {
        var field = new AnswerField(label);
        field.Box.PasteEnded += (_, e) => EndPaste(e.Taken);
        field.Box.UserEdited += (_, _) => _acceptWaits = false;
        _fields.Add(field);
        // The toolkit takes "__" for the access key "_", so text without a key goes past it.
        object content = Mnemonics.Key(label) is null
            ? new TextBlock { Text = Mnemonics.Plain(label), TextWrapping = TextWrapping.Wrap }
            : label;
        var named = new Label { Content = content, Target = field.Box };
        FieldList.Children.Add(new StackPanel { Spacing = 4, Children = { named, field.View } });
    }

    /// <summary>
    /// Takes the answers, or waits for a paste, so that no half of an answer goes out. An edit ends
    /// the wait, as the paste would send what is typed so far. A lost text has to be entered again.
    /// </summary>
    private void Accept()
    {
        if (_fields.Find(field => field.IsLost) is { } lost)
        {
            _acceptWaits = false;
            lost.Box.Focus();
            return;
        }
        _acceptWaits = _fields.Exists(field => field.Box.IsPasting);
        if (_acceptWaits)
        {
            return;
        }
        var answers = new List<SecretText>();
        try
        {
            _fields.ForEach(field => answers.Add(field.Box.Take()));
        }
        catch (Exception e)
        {
            // Without the lost part the rest is no answer.
            answers.ForEach(answer => answer.Dispose());
            Clear(e);
            return;
        }
        Answer(answers);
    }

    /// <summary>After a paste that brought nothing the user decides again.</summary>
    private void EndPaste(bool taken)
    {
        _acceptWaits &= taken;
        if (_acceptWaits)
        {
            Accept();
        }
    }

    /// <summary>Passes the answer on. Nothing typed stays in the fields, also after a failure.</summary>
    private void Answer(List<SecretText>? answers)
    {
        Exception? failure = null;
        try
        {
            _answered?.Invoke(answers);
        }
        catch (Exception e)
        {
            answers?.ForEach(answer => answer.Dispose());
            failure = e;
        }
        Clear(failure);
    }

    /// <summary>Empties every field, then throws the first failure.</summary>
    /// <param name="failure">One from before, or null.</param>
    private void Clear(Exception? failure)
    {
        _acceptWaits = false;
        foreach (var field in _fields)
        {
            try
            {
                field.Box.Clear();
            }
            catch (Exception e)
            {
                // The other fields must not keep their passwords.
                failure ??= e;
            }
        }
        if (failure is not null)
        {
            ExceptionDispatchInfo.Throw(failure);
        }
    }
}
