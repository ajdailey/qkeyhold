using Avalonia.Automation.Peers;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using QKeyhold.App.Command;
using QKeyhold.App.I18n;
using QKeyhold.Ui.Databases;

namespace QKeyhold.Ui.Tests.Databases;

/// <summary>The search in the real window, with its keys.</summary>
public sealed class SearchViewTests : IDisposable
{
    private readonly DatabaseFixture _fixture = new();

    private SearchBar Bar => _fixture.Tab.Panes.Entries.Search;

    public void Dispose() => _fixture.Dispose();

    [AvaloniaFact]
    public async Task Each_key_searches_and_Escape_gives_the_group_back()
    {
        await _fixture.Open(MockContent.Personal());
        var all = _fixture.Entries.Count;

        _fixture.Press(PhysicalKey.F, RawInputModifiers.Control);
        Assert.Same(Bar.Box, _fixture.Focused);
        _fixture.Type("mail");
        await Found(Messages.Format(UiText.SearchFound, 3));
        Assert.Equal(["Mail example.com", "Mail for newsletters", "Webmail"], _fixture.Titles());
        Assert.Contains("3 entries", _fixture.AllText());
        _fixture.Type(" port");
        await Found(Messages.Get(UiText.SearchOneFound));
        _fixture.Press(PhysicalKey.Escape);

        Assert.Equal(all, _fixture.Entries.Count);
        Assert.Null(Bar.Result);
        Assert.False(Bar.HasText);
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.ArrowDown)]
    public async Task A_key_goes_on_to_the_first_entry_and_Escape_ends_it_from_there(
        PhysicalKey key
    )
    {
        await _fixture.Open(MockContent.Personal());
        _fixture.Press(PhysicalKey.F, RawInputModifiers.Control);
        _fixture.Type("router");
        await Found(Messages.Get(UiText.SearchOneFound));

        _fixture.Press(key);

        Assert.Equal(0, Assert.IsType<EntryLine>(_fixture.Focused).Index);
        await Wait.Until(() => _fixture.Tab.Panes.Details.Parts is not null);
        _fixture.Press(PhysicalKey.Escape);
        Assert.Equal(12, _fixture.Entries.Count);
        // The entry stays selected in the whole list.
        Assert.Equal("Home router", _fixture.Titles()[_fixture.Entries.SelectedIndex]);
    }

    [AvaloniaFact]
    public async Task The_choices_search_again()
    {
        await _fixture.Open(MockContent.Personal());
        _fixture.Groups.Choose(1);
        _fixture.Press(PhysicalKey.F, RawInputModifiers.Control);
        _fixture.Type("^.*shop");
        await Found(Messages.Format(UiText.SearchFound, 0));
        Assert.Contains(Messages.Get(UiText.EntriesNotFound), _fixture.AllText());

        Bar.Pattern.IsChecked = true;
        await Found(Messages.Get(UiText.SearchOneFound));
        Bar.Where.SelectedIndex = 1;
        await Found(Messages.Format(UiText.SearchFound, 0));
        // Another group without a search in all groups keeps the text.
        _fixture.Groups.Choose(3);

        await Found(Messages.Get(UiText.SearchOneFound));
        Assert.Equal("^.*shop", Bar.Box.Text);
    }

    [AvaloniaFact]
    public async Task A_lock_takes_what_was_typed_and_keeps_the_choices()
    {
        await _fixture.Open(MockContent.Personal());
        _fixture.Press(PhysicalKey.F, RawInputModifiers.Control);
        Bar.Pattern.IsChecked = true;
        _fixture.Type("mock-typed(");
        await Wait.Until(() => Bar.Result is not null);

        _fixture.Press(PhysicalKey.L, RawInputModifiers.Control);

        Assert.DoesNotContain("mock-typed", _fixture.AllText());
        Assert.Equal("", Bar.Box.Text ?? "");
        Assert.Null(Bar.Result);
        Assert.False(Bar.Box.CanUndo);
        Assert.True(Bar.Pattern.IsChecked);
        await _fixture.Cleared();
        await _fixture.Unlock();
        Assert.Equal(12, _fixture.Entries.Count);
    }

    [AvaloniaTheory]
    [InlineData(1280)]
    [InlineData(900)]
    [InlineData(480)]
    public async Task The_field_has_room_in_every_window(double width)
    {
        _fixture.Resize(width, 640);
        await _fixture.Open(MockContent.Personal());
        _fixture.Layout();

        Assert.True(Bar.Box.Bounds.Width >= 100, $"{Bar.Box.Bounds.Width}");
        Assert.InRange(Bar.Pattern.Bounds.Right, 1, Bar.Bounds.Width);
        Assert.False(Bar.Box.Bounds.Intersects(Bar.Where.Bounds));
        Assert.False(Bar.Where.Bounds.Intersects(Bar.Pattern.Bounds));
        // The name stays whole where the word is short.
        Assert.Equal(
            Messages.Get(UiText.SearchPattern),
            ControlAutomationPeer.CreatePeerForElement(Bar.Pattern).GetName()
        );
        Assert.Equal(
            width < 1000 ? UiText.SearchPatternShort : UiText.SearchPattern,
            Enum.GetValues<UiText>()
                .First(text =>
                    text is UiText.SearchPattern or UiText.SearchPatternShort
                    && Messages.Get(text) == (string?)Bar.Pattern.Content
                )
        );
    }

    /// <summary>The menu item, which needs no key.</summary>
    [AvaloniaFact]
    public async Task The_menu_goes_to_the_field_too()
    {
        await _fixture.Open(MockContent.Personal());

        _fixture.Run(CommandId.Search);

        Assert.Same(Bar.Box, _fixture.Focused);
    }

    private Task Found(string expected) => Wait.Until(() => Bar.Result == expected);
}
