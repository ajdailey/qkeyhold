using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using QKeyhold.App.I18n;
using QKeyhold.Ui.Databases;

namespace QKeyhold.Ui.Tests.Databases;

/// <summary>What a screen reader gets from the window.</summary>
public sealed class ScreenReaderTests : IDisposable
{
    private readonly DatabaseFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    [AvaloniaFact]
    public async Task A_group_has_name_number_level_and_state()
    {
        await _fixture.Open(MockContent.Personal());
        var tree = Peer(_fixture.Groups);
        var websites = Line(_fixture.Groups, 2);

        Assert.Equal(AutomationControlType.Tree, tree.GetAutomationControlType());
        Assert.Equal("Groups", tree.GetName());
        Assert.Equal(AutomationControlType.TreeItem, websites.GetAutomationControlType());
        Assert.Equal("Websites, 4 entries, Level 2", websites.GetName());
        Assert.Equal((3, 8), (websites.GetPositionInSet(), websites.GetSizeOfSet()));
        var state = websites.GetProvider<IExpandCollapseProvider>()!;
        Assert.Equal(ExpandCollapseState.Expanded, state.ExpandCollapseState);
        Assert.Equal(
            ExpandCollapseState.LeafNode,
            Line(_fixture.Groups, 1).GetProvider<IExpandCollapseProvider>()!.ExpandCollapseState
        );

        state.Collapse();
        _fixture.Layout();

        Assert.Equal(7, _fixture.Groups.Count);
        Line(_fixture.Groups, 1).GetProvider<ISelectionItemProvider>()!.Select();
        _fixture.Layout();
        Assert.Equal(3, _fixture.Entries.Count);
        Assert.Equal(
            "Mail, 3 entries, Level 2",
            Assert.Single(tree.GetProvider<ISelectionProvider>()!.GetSelection()).GetName()
        );
    }

    [AvaloniaFact]
    public async Task An_entry_has_every_cell_in_its_name_and_takes_the_focus()
    {
        await _fixture.Open(MockContent.Personal());
        var list = Peer(_fixture.Entries);
        Assert.Equal(AutomationControlType.List, list.GetAutomationControlType());
        Assert.Equal("Entries", list.GetName());

        _fixture.Press(PhysicalKey.ArrowDown);

        var line = Line(_fixture.Entries, 0);
        Assert.True(line.HasKeyboardFocus());
        Assert.Equal(
            "Backup drive, User name: alex, Address: nas.example.com, Changed: 2026-11-02",
            line.GetName()
        );
        Assert.Equal(
            "Tax portal, Expired, User name: alex.example, Address: tax.example.com, Changed: 2025-04-11",
            Line(_fixture.Entries, 9).GetName()
        );
        Assert.Null(line.GetProvider<IExpandCollapseProvider>());
        Assert.Equal((1, 12), (line.GetPositionInSet(), line.GetSizeOfSet()));
        Assert.Empty(line.GetChildren());
    }

    /// <summary>The dots of a hidden value are no text to read out.</summary>
    [AvaloniaFact]
    public async Task A_hidden_value_is_called_hidden()
    {
        await _fixture.Open(
            MockContent.With(
                "<Entry>"
                    + MockContent.Field("Title", "One")
                    + MockContent.Field("UserName", "mock", isProtected: true)
                    + MockContent.Field("Password", "mock", isProtected: true)
                    + "</Entry>"
            )
        );
        _fixture.Press(PhysicalKey.ArrowDown);
        await Wait.Until(() => _fixture.AllText().Contains(Messages.Get(UiText.DetailsPassword)));

        Assert.Equal("One, User name: Hidden", Line(_fixture.Entries, 0).GetName());
        var names = _fixture
            .Tab.Panes.Details.GetVisualDescendants()
            .OfType<TextCell>()
            .Select(cell => Peer(cell).GetName())
            .ToList();
        Assert.Equal(["One", "Hidden", "Hidden"], names);
    }

    [AvaloniaFact]
    public async Task Every_control_that_takes_the_focus_has_a_name_without_marks()
    {
        await _fixture.Open(MockContent.Personal());
        Check();
        _fixture.Press(PhysicalKey.L, RawInputModifiers.Control);
        Check();
        Assert.Equal("mock, Locked", Peer(_fixture.View.Heads.Single()).GetName());

        void Check()
        {
            _fixture.Layout();
            var controls = _fixture
                .Window.GetVisualDescendants()
                .OfType<Control>()
                .Where(each =>
                    each.Focusable && each.IsEffectivelyVisible && each.IsEffectivelyEnabled
                )
                .ToList();
            Assert.NotEmpty(controls);
            Assert.All(controls, control =>
            {
                var name = Peer(control).GetName();
                Assert.False(string.IsNullOrWhiteSpace(name), control.ToString());
                Assert.DoesNotContain("_", name);
            });
        }
    }

    private static AutomationPeer Peer(Control control) =>
        ControlAutomationPeer.CreatePeerForElement(control);

    private static AutomationPeer Line(RowPanel panel, int index) =>
        Peer(panel.Lines.First(line => line.Index == index));
}
