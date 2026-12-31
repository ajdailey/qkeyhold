using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Headless.XUnit;
using QKeyhold.Ui.Secrets;

namespace QKeyhold.Ui.Tests.Secrets;

/// <summary>What a screen reader and other programs learn about a secret field.</summary>
public sealed class SecretFieldPeerTests : IDisposable
{
    private readonly SecretFieldFixture _fixture = new();

    private SecretField Field => _fixture.Field;

    public void Dispose() => _fixture.Dispose();

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_whole_tree_is_the_same_with_and_without_a_text(bool shown)
    {
        Field.IsShown = shown;
        _fixture.Window.UpdateLayout();
        var peer = ControlAutomationPeer.CreatePeerForElement(Field);
        var changes = new List<object?>();
        peer.PropertyChanged += (_, e) => changes.AddRange([e.OldValue, e.NewValue]);
        var before = Describe(peer);

        _fixture.Type("mock-password");
        _fixture.Window.UpdateLayout();

        Assert.Equal(before, Describe(peer));
        Assert.DoesNotContain(changes, value => value is string or int);
    }

    [AvaloniaFact]
    public void It_is_a_named_password_field_with_a_state()
    {
        AutomationProperties.SetName(Field, "Mock");
        var peer = ControlAutomationPeer.CreatePeerForElement(Field);
        var told = new List<object?>();
        peer.PropertyChanged += (_, e) =>
        {
            if (e.Property == AutomationElementIdentifiers.HelpTextProperty)
            {
                told.Add(e.NewValue);
            }
        };

        Assert.Equal("Mock", peer.GetName());
        Assert.Equal(AutomationControlType.Edit, peer.GetAutomationControlType());
        Assert.True(peer.IsPassword());
        Assert.True(string.IsNullOrEmpty(peer.GetHelpText()));

        Field.IsShown = true;
        Assert.True(peer.IsPassword());
        _fixture.Press(Avalonia.Input.PhysicalKey.A);
        _fixture.Type("A");
        Assert.Equal("Shown. Caps.", peer.GetHelpText());
        Field.IsShown = false;
        Assert.Equal(["Shown.", "Shown. Caps.", "Caps."], told);

        var part = Assert.Single(All(peer), each =>
            each.GetProvider<IToggleProvider>() is not null
        );
        Assert.Equal("Show", part.GetName());
    }

    [AvaloniaFact]
    public void Another_program_can_fill_in_an_empty_field_but_not_read_or_change_it()
    {
        var value = ControlAutomationPeer
            .CreatePeerForElement(Field)
            .GetProvider<IValueProvider>()!;
        value.SetValue(null);
        Assert.Throws<ArgumentException>(() => value.SetValue("a\nb"));
        Assert.Equal([SecretRefusal.SeveralLines], _fixture.Refusals);
        value.SetValue("mock-password");
        Assert.Equal(SecretState.Edited, Field.State);
        Assert.Equal("", value.Value);

        // A program that inserts a character sets the value it read, with the character in it.
        Assert.Throws<ElementNotEnabledException>(() => value.SetValue(value.Value + "x"));
        Assert.Throws<ElementNotEnabledException>(() => value.SetValue(null));

        Assert.Equal("mock-password", _fixture.Taken());
        Field.IsEnabled = false;
        Assert.Throws<ElementNotEnabledException>(() => value.SetValue("mock"));
        Assert.True(Field.IsEmpty);
    }

    private static IEnumerable<AutomationPeer> All(AutomationPeer peer) =>
        peer.GetChildren().SelectMany(All).Append(peer);

    private static string Describe(AutomationPeer peer) =>
        string.Join(
            '|',
            peer.GetClassName(),
            peer.GetName(),
            peer.GetHelpText(),
            peer.GetItemStatus(),
            peer.GetItemType(),
            peer.GetPlaceholderText(),
            peer.GetBoundingRectangle(),
            peer.GetProvider<IValueProvider>()?.Value,
            string.Join(',', peer.GetChildren().Select(Describe))
        );
}
