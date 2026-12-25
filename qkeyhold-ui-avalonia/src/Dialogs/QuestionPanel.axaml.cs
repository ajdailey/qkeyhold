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
    private const char _hidden = '\u2022';

    private readonly List<TextBox> _fields = [];
    private readonly Action<IReadOnlyList<SecretText>?>? _answered;
    private readonly bool _declineIsDefault;

    /// <summary>Creates a panel without a question, for the designer.</summary>
    public QuestionPanel() => InitializeComponent();

    /// <summary>Creates a panel.</summary>
    /// <param name="form">The question.</param>
    /// <param name="answered">Takes the answers, or null.</param>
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
    internal IReadOnlyList<TextBox> Fields => _fields;

    /// <summary>The first field, or the default button.</summary>
    internal Control First =>
        _fields.Count > 0 ? _fields[0]
        : _declineIsDefault ? DeclineButton
        : AcceptButton;

    /// <summary>Empties the fields.</summary>
    internal void Clear() => _fields.ForEach(box => box.Clear());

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

    private void Add(QuestionField field)
    {
        var box = new TextBox
        {
            PasswordChar = field.Secret ? _hidden : default,
            // The undo history would keep what was typed.
            IsUndoEnabled = !field.Secret,
        };
        AutomationProperties.SetName(box, Mnemonics.Plain(field.Label));
        _fields.Add(box);
        // The toolkit takes "__" for the access key "_", so text without a key goes past it.
        object content = Mnemonics.Key(field.Label) is null
            ? new TextBlock
            {
                Text = Mnemonics.Plain(field.Label),
                TextWrapping = TextWrapping.Wrap,
            }
            : field.Label;
        var label = new Label { Content = content, Target = box };
        FieldList.Children.Add(new StackPanel { Spacing = 4, Children = { label, box } });
    }

    /// <summary>
    /// Passes the answers on. The text box keeps its text as strings, which nothing can clear, so
    /// they are copied here and the owner empties the fields before the answer goes on.
    /// </summary>
    private void Accept() => Answer([.. _fields.Select(box => new SecretText(box.Text))]);

    private void Answer(IReadOnlyList<SecretText>? answers) => _answered?.Invoke(answers);
}
