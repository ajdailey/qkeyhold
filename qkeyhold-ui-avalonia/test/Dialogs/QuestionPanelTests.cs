using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Core.Security;
using QKeyhold.Ui.Dialogs;
using QKeyhold.Ui.Tests.Secrets;

namespace QKeyhold.Ui.Tests.Dialogs;

/// <summary>What the panel shows, and its keys.</summary>
public sealed class QuestionPanelTests : IDisposable
{
    private readonly SecretBuffers _buffers = new();
    private readonly List<IReadOnlyList<SecretText>?> _answers = [];
    private Window? _window;

    public void Dispose()
    {
        foreach (var secret in _answers.OfType<IReadOnlyList<SecretText>>().SelectMany(all => all))
        {
            secret.Dispose();
        }
        _window?.Close();
        _buffers.Dispose();
    }

    [AvaloniaFact]
    public void Enter_sends_what_was_typed_and_the_field_shows_none_of_it()
    {
        var panel = Show(Form() with { Fields = ["_Password:", "_Repeat:"] });
        var box = panel.Fields[0].Box;
        Assert.Same(box, panel.First);
        Assert.False(box.IsShown);

        _window!.KeyTextInput("mock-password");
        Press(PhysicalKey.Enter);

        var answer = Assert.Single(_answers)!;
        Assert.Equal(["mock-password", ""], answer.Select(each => each.Span.ToString()));
        _buffers.CheckCleared();
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.Escape, false)]
    [InlineData(PhysicalKey.Escape, true)]
    [InlineData(PhysicalKey.Enter, true)]
    public void Escape_declines_and_so_does_Enter_where_that_is_the_default(
        PhysicalKey key,
        bool declineIsDefault
    )
    {
        Show(Form() with { DeclineIsDefault = declineIsDefault, Fields = ["_Name:"] });
        _window!.KeyTextInput("mock-password");

        Press(key);

        Assert.Null(Assert.Single(_answers));
        _buffers.CheckCleared();
    }

    [AvaloniaTheory]
    [InlineData(false, "AcceptButton")]
    [InlineData(true, "DeclineButton")]
    public void Without_a_field_the_default_button_comes_first(bool declineIsDefault, string name)
    {
        var panel = Show(Form() with { DeclineIsDefault = declineIsDefault });

        Assert.Equal(name, panel.First.Name);
        Press(PhysicalKey.Enter);
        Assert.Equal(declineIsDefault, Assert.Single(_answers) is null);
    }

    [AvaloniaFact]
    public void Text_without_an_access_key_gets_none()
    {
        var panel = Show(Form() with { Title = "_File a_b", Fields = ["a__b", "_Name:"] });

        var labels = panel.GetVisualDescendants().OfType<Label>().ToList();
        Assert.Equal("_File a_b", panel.FindControl<TextBlock>("TitleText")!.Text);
        Assert.Equal("a_b", Assert.IsType<TextBlock>(labels[0].Content).Text);
        Assert.Empty(labels[0].GetVisualDescendants().OfType<AccessText>());
        Assert.Single(labels[1].GetVisualDescendants().OfType<AccessText>());
        AccessKeys.CheckControls(panel);
    }

    [AvaloniaFact]
    public void An_access_key_moves_the_focus_to_its_field()
    {
        var panel = Show(Form() with { Fields = ["_Password:", "_Repeat:"] });

        _window!.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.Alt);
        _window!.KeyPressQwerty(PhysicalKey.R, RawInputModifiers.Alt);

        Assert.True(panel.Fields[1].Box.IsFocused);
    }

    [AvaloniaFact]
    public void Only_the_given_texts_show()
    {
        var panel = Show(Form() with { Quote = "mock", QuoteLabel = "Quoted", Text = "Body" });

        Assert.True(panel.FindControl<Control>("QuoteBox")!.IsVisible);
        Assert.True(panel.FindControl<Control>("BodyText")!.IsVisible);
        Assert.False(panel.FindControl<Control>("HintText")!.IsVisible);
    }

    private static QuestionForm Form() => new("Title", UiText.ButtonOk, UiText.ButtonCancel);

    private QuestionPanel Show(QuestionForm form)
    {
        var panel = new QuestionPanel(form, _answers.Add);
        _window = new Window { Content = panel };
        _window.Show();
        _window.UpdateLayout();
        panel.First.Focus();
        return panel;
    }

    private void Press(PhysicalKey key)
    {
        _window!.KeyPressQwerty(key, RawInputModifiers.None);
        _window!.KeyReleaseQwerty(key, RawInputModifiers.None);
    }
}
