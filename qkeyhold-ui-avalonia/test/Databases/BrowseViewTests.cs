using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using QKeyhold.App.Command;
using QKeyhold.App.Config;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Ui.Databases;
using QKeyhold.Ui.Secrets;

namespace QKeyhold.Ui.Tests.Databases;

/// <summary>Groups, entries and details of an open database, with the keys and the mouse of a user.</summary>
public sealed class BrowseViewTests : IDisposable
{
    private static readonly string[] _all =
    [
        "Backup drive",
        "Club members area",
        "Forum example.com",
        "Home router",
        "Mail example.com",
        "Mail for newsletters",
        "Online bank",
        "Photo album shared with the family and with all neighbors from the street",
        "Shop example.com",
        "Tax portal",
        "Travel tickets",
        "Webmail",
    ];

    private readonly DatabaseFixture _fixture = new();

    private EntryHeader Header => _fixture.Tab.Panes.Entries.Header;

    public void Dispose() => _fixture.Dispose();

    [AvaloniaFact]
    public async Task The_arrow_keys_go_through_the_entries_and_show_their_details()
    {
        await Open();
        Assert.Equal(_all, _fixture.Titles());
        Assert.Contains(Messages.Get(UiText.DetailsEmpty), _fixture.AllText());

        _fixture.Press(PhysicalKey.ArrowDown);
        await Details("nas.example.com");
        Assert.IsType<EntryLine>(_fixture.Focused);
        for (var i = 0; i < 4; i++)
        {
            _fixture.Press(PhysicalKey.ArrowDown);
        }
        await Details("Main mailbox.");

        var text = _fixture.AllText();
        Assert.Contains("https://mail.example.com", text);
        Assert.Contains(ShownText.Hidden.Text, text);
        Assert.Contains("server-settings.txt", text);
        Assert.Contains("daily", text);
        Assert.Contains("Recovery code", text);
        Assert.Contains("2027-12-01", text);
        Assert.DoesNotContain("mock-", text);
        _fixture.Press(PhysicalKey.End);
        Assert.Equal(11, _fixture.Entries.SelectedIndex);
        _fixture.Press(PhysicalKey.ArrowDown);
        Assert.Equal(11, _fixture.Entries.SelectedIndex);
        _fixture.Press(PhysicalKey.Home);
        Assert.Equal(0, ((RowView)_fixture.Focused!).Index);
    }

    [AvaloniaFact]
    public async Task The_mouse_selects_a_group_and_an_entry()
    {
        await Open();

        Click(_fixture.Groups, 1);

        Assert.Equal(["Mail example.com", "Mail for newsletters", "Webmail"], _fixture.Titles());
        Assert.IsType<GroupLine>(_fixture.Focused);
        Assert.Contains("3 entries", _fixture.AllText());
        Click(_fixture.Entries, 1);
        await Details("https://news.example.com/");
        // A click below the last row changes nothing.
        _fixture.Click(_fixture.Entries, 50, 200);
        Assert.Equal(1, _fixture.Entries.SelectedIndex);
        // The details of an entry that the next group does not list go.
        Click(_fixture.Groups, 4);
        Assert.Equal([Messages.Get(UiText.EntriesEmpty)], Visible("This group"));
        Assert.DoesNotContain("https://news.example.com/", _fixture.AllText());
    }

    [AvaloniaFact]
    public async Task The_tree_opens_closes_and_goes_in_and_out_with_the_arrow_keys()
    {
        await Open();
        _fixture.Groups.TakeFocus();
        _fixture.Layout();
        Assert.Equal(8, _fixture.Groups.Count);

        for (var i = 0; i < 2; i++)
        {
            _fixture.Press(PhysicalKey.ArrowDown);
        }
        _fixture.Press(PhysicalKey.ArrowRight);
        Assert.Equal(3, _fixture.Groups.SelectedIndex);
        Assert.Equal(["Shop example.com", "Travel tickets"], _fixture.Titles());
        _fixture.Press(PhysicalKey.ArrowLeft);
        Assert.Equal(2, _fixture.Groups.SelectedIndex);
        _fixture.Press(PhysicalKey.ArrowLeft);
        Assert.Equal(7, _fixture.Groups.Count);
        _fixture.Press(PhysicalKey.ArrowRight);
        Assert.Equal(8, _fixture.Groups.Count);
        Assert.Equal(2, ((RowView)_fixture.Focused!).Index);
        _fixture.Press(PhysicalKey.ArrowLeft);
        _fixture.Press(PhysicalKey.ArrowLeft);
        Assert.Equal(0, _fixture.Groups.SelectedIndex);
        // The root is in no group.
        _fixture.Press(PhysicalKey.ArrowLeft);
        Assert.Equal(1, _fixture.Groups.Count);
        _fixture.Press(PhysicalKey.ArrowLeft);
        Assert.Equal(0, _fixture.Groups.SelectedIndex);
    }

    [AvaloniaFact]
    public async Task The_sign_of_a_group_opens_it_without_a_change_of_the_selection()
    {
        await Open();

        _fixture.Click(Line(_fixture.Groups, 2), 28, 14);

        Assert.Equal(7, _fixture.Groups.Count);
        Assert.Equal(0, _fixture.Groups.SelectedIndex);
        _fixture.Click(Line(_fixture.Groups, 2), 90, 14, count: 2);
        Assert.Equal(8, _fixture.Groups.Count);
        Assert.Equal(2, _fixture.Groups.SelectedIndex);
    }

    [AvaloniaFact]
    public async Task A_header_sorts_and_shows_the_order()
    {
        await Open();

        _fixture.Click(Button(1), 12, 12);
        await Wait.Until(() => _fixture.Titles()[0] == "Home router");
        _fixture.Click(Button(1), 12, 12);
        await Wait.Until(() => _fixture.Titles()[0] == "Webmail");

        Assert.Equal(
            Messages.Get(UiText.SortedDown),
            Avalonia.Automation.AutomationProperties.GetItemStatus(Button(1))
        );
        Assert.Null(Avalonia.Automation.AutomationProperties.GetItemStatus(Button(0)));
    }

    /// <summary>The Tab key stops at the headers once. From there the arrow keys do the rest.</summary>
    [AvaloniaFact]
    public async Task The_Tab_key_reaches_every_part()
    {
        await Open();
        _fixture.Press(PhysicalKey.ArrowDown);
        await Details("nas.example.com");
        var found = new List<string>();

        for (var i = 0; i < 16; i++)
        {
            found.Add(_fixture.Focused!.GetType().Name);
            _fixture.Press(PhysicalKey.Tab);
        }

        Assert.Equal([nameof(EntryLine), nameof(Divider), nameof(ScrollViewer)], found.Take(3));
        Assert.Contains(nameof(TabHead), found);
        Assert.Contains(nameof(GroupLine), found);
        Assert.Contains(nameof(Button), found);
        Assert.Equal(2, found.Count(name => name == nameof(Divider)));
        Assert.Equal(1, found.Count(name => name == nameof(Button)));
        // Copy for user name, password and address, and Show.
        Assert.Equal(4, found.Count(name => name == nameof(FieldButton)));
        Assert.Equal(
            [nameof(TextBox), nameof(ComboBox), nameof(CheckBox), nameof(Button)],
            found.SkipWhile(name => name != nameof(TextBox)).Take(4)
        );
        // And back again.
        _fixture.Entries.TakeFocus();
        _fixture.Layout();
        _fixture.Press(PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.IsType<Button>(_fixture.Focused);
        _fixture.Press(PhysicalKey.ArrowRight);
        Assert.Same(Button(1), _fixture.Focused);
        _fixture.Press(PhysicalKey.Enter);
        await Wait.Until(() => _fixture.Titles()[0] == "Home router");
    }

    [AvaloniaFact]
    public async Task The_arrow_keys_scroll_the_details()
    {
        var notes = string.Join("\n", Enumerable.Range(0, 200).Select(i => $"line {i}"));
        await _fixture.Open(
            MockContent.With(MockContent.Entry("One", more: MockContent.Field("Notes", notes)))
        );
        _fixture.Press(PhysicalKey.ArrowDown);
        await Details("line 199");
        var scroll = _fixture
            .Tab.Panes.Details.GetVisualDescendants()
            .OfType<ScrollViewer>()
            .First();
        scroll.Focus();

        _fixture.Press(PhysicalKey.ArrowDown);
        Assert.True(scroll.Offset.Y > 0);
        _fixture.Press(PhysicalKey.End);
        Assert.True(scroll.Offset.Y > 2000);
        _fixture.Press(PhysicalKey.Home);
        Assert.Equal(0, scroll.Offset.Y);
    }

    [AvaloniaFact]
    public async Task The_layout_changes_with_the_menu_and_is_kept()
    {
        await Open(1280, 800);
        _fixture.Press(PhysicalKey.ArrowDown);
        await Details("nas.example.com");
        var (entries, details) = (_fixture.Tab.Panes.Entries, _fixture.Tab.Panes.Details);
        Assert.True(Place(details).X >= Place(entries).Right - 1);

        _fixture.Run(CommandId.DetailsBelow);
        _fixture.Layout();

        Assert.True(Place(details).Y >= Place(entries).Bottom - 1);
        await Kept(new LayoutSettings() with { Details = DetailsPlace.Below });
        Assert.Contains("nas.example.com", _fixture.AllText());
    }

    /// <summary>A narrow window hides address and changed when the details are on the right.</summary>
    [AvaloniaTheory]
    [InlineData(900, DetailsPlace.Right, 2)]
    [InlineData(900, DetailsPlace.Below, 4)]
    [InlineData(1000, DetailsPlace.Right, 4)]
    [InlineData(480, DetailsPlace.Right, 2)]
    public async Task The_width_of_the_window_decides_about_the_columns(
        int width,
        DetailsPlace place,
        int expected
    )
    {
        await Open(width, 640);
        _fixture.Run(place == DetailsPlace.Right ? CommandId.DetailsRight : CommandId.DetailsBelow);
        _fixture.Layout();

        Assert.Equal(expected, Header.Children.OfType<Button>().Count(each => each.IsVisible));
        // No part lies outside the window or over another one.
        var panes = _fixture.Tab.Panes;
        var (groups, entries, details) = (
            Place(panes.Groups),
            Place(panes.Entries),
            Place(panes.Details)
        );
        Assert.True(groups.Right <= entries.X + 1 && groups.Width > 40);
        Assert.True(entries.Width >= width * 0.4);
        Assert.True(details.Right <= width && details.Bottom <= 640);
        Assert.True(Header.Widths.Title >= entries.Width * 0.3);
    }

    [AvaloniaFact]
    public async Task A_divider_moves_with_the_mouse_and_saves_once_at_the_end()
    {
        await Open(1280, 800);
        var saves = 0;
        _fixture.View.LayoutChanged += _ => saves++;
        var divider = Dividers()[0];
        _fixture.Layout();
        var start = divider.TranslatePoint(new Point(4, 100), _fixture.Window)!.Value;

        _fixture.Window.MouseMove(start);
        _fixture.Window.MouseDown(start, MouseButton.Left);
        for (var i = 1; i <= 5; i++)
        {
            _fixture.Window.MouseMove(start + new Point(i * 10, 0));
            _fixture.Layout();
        }
        Assert.Equal(0, saves);
        _fixture.Window.MouseUp(start + new Point(50, 0), MouseButton.Left);

        Assert.Equal(1, saves);
        await Kept(new LayoutSettings() with { GroupsWidth = 266 });
        Assert.Equal(266, Place(_fixture.Tab.Panes.Groups).Width, 1.0);

        divider.Focus();
        _fixture.Press(PhysicalKey.ArrowLeft);
        await Kept(new LayoutSettings() with { GroupsWidth = 250 });
    }

    [AvaloniaFact]
    public async Task The_border_of_two_columns_follows_the_mouse()
    {
        await Open(1280, 800);
        var border = Header.Children.OfType<Divider>().ElementAt(1);
        _fixture.Layout();
        var start = border.TranslatePoint(new Point(4, 10), _fixture.Window)!.Value;

        _fixture.Window.MouseMove(start);
        _fixture.Window.MouseDown(start, MouseButton.Left);
        _fixture.Window.MouseMove(start + new Point(30, 0));
        _fixture.Layout();
        _fixture.Window.MouseUp(start + new Point(30, 0), MouseButton.Left);

        var changed = new LayoutSettings() with { UserNameWidth = 146, AddressWidth = 161 };
        await Kept(changed);
        Assert.Equal(
            start.X + 30,
            border.TranslatePoint(new Point(4, 10), _fixture.Window)!.Value.X,
            1.0
        );
        Button(1).Focus();
        _fixture.Press(PhysicalKey.ArrowRight, RawInputModifiers.Shift);
        await Kept(changed with { UserNameWidth = 162 });
    }

    /// <summary>The widths of hidden columns stay as the user set them.</summary>
    [AvaloniaFact]
    public async Task A_narrow_window_keeps_the_widths_of_hidden_columns()
    {
        await Open(900, 640);
        Button(1).Focus();

        _fixture.Press(PhysicalKey.ArrowRight, RawInputModifiers.Shift);

        var shown = (int)Math.Round(Header.Widths.UserName);
        Assert.NotEqual(116, shown);
        await Kept(new LayoutSettings() with { UserNameWidth = shown });
    }

    [AvaloniaFact]
    public async Task Each_tab_keeps_what_it_shows()
    {
        await Open();
        Click(_fixture.Groups, 1);
        var one = _fixture.Tab;
        await _fixture.Open(MockContent.With(MockContent.Entry("Other")), "other.kdbx");
        Assert.Equal(["Other"], _fixture.Titles());

        _fixture.Click(_fixture.View.Heads.First());

        Assert.Same(one, _fixture.Tab);
        Assert.Equal(["Mail example.com", "Mail for newsletters", "Webmail"], _fixture.Titles());
        Assert.Equal("mock.kdbx - QKeyhold", _fixture.Window.Title);
        Assert.Contains("3 entries", _fixture.AllText());
        var close = _fixture.View.Heads.Last().GetVisualDescendants().OfType<Button>().Single();
        _fixture.Click(close, 5, 5);
        Assert.Same(one, Assert.Single(_fixture.View.Heads).Tab);
        Assert.Same(one, _fixture.Tab);
        _fixture.Press(PhysicalKey.W, RawInputModifiers.Control);
        Assert.Null(_fixture.View.Selected);
        Assert.True(_fixture.View.Start.IsVisible);
    }

    [AvaloniaFact]
    public async Task A_database_for_reading_only_says_why()
    {
        // Without identities.
        await _fixture.Open(
            MockContent.With("<Entry><String><Key>Title</Key><Value>One</Value></String></Entry>")
        );
        var reason = _fixture.Tab.ReadOnly!;
        Assert.Equal(
            2,
            Visible(reason).Length + Visible(Messages.Get(UiText.StatusReadOnly)).Length
        );
        var close = _fixture
            .Tab.GetVisualDescendants()
            .OfType<Button>()
            .First(button => button.Classes.Contains("quiet"));

        _fixture.Click(close, 5, 5);

        Assert.Empty(Visible(reason));
        Assert.Single(Visible(Messages.Get(UiText.StatusReadOnly)));
        Assert.Same(_fixture.Entries, _fixture.Focused);
    }

    /// <summary>No text of a file can be copied in this version, as nothing would clear the clipboard.</summary>
    [AvaloniaFact]
    public async Task No_part_of_an_open_database_is_a_field_to_copy_from()
    {
        await Open();
        _fixture.Press(PhysicalKey.ArrowDown);
        await Details("nas.example.com");

        Assert.DoesNotContain(
            _fixture
                .Tab.GetVisualDescendants()
                .Where(each => ((Control)each).IsEffectivelyVisible)
                .Except([_fixture.Tab.Panes.Entries.Search.Box]),
            each => each is TextBox or SelectableTextBlock or SecretField
        );
    }

    [AvaloniaFact]
    public async Task A_larger_text_gets_higher_rows()
    {
        await Open();
        var before = Line(_fixture.Entries, 0).Bounds.Height;

        const double size = 40;
        _fixture.Window.SetValue(TextElement.FontSizeProperty, size);
        _fixture.Layout();

        var line = Line(_fixture.Entries, 0);
        Assert.Equal(28, before);
        // How high a line of text is differs with the font of the system.
        var text = line.GetVisualDescendants().OfType<TextBlock>().First();
        Assert.InRange(text.DesiredSize.Height, size, line.Bounds.Height);
    }

    private async Task Open(int width = 1280, int height = 800)
    {
        _fixture.Resize(width, height);
        await _fixture.Open(MockContent.Personal());
    }

    /// <summary>The settings are saved on a worker.</summary>
    private Task Kept(LayoutSettings layout) =>
        Wait.Until(() => _fixture.Main.Settings.Current.Layout == layout);

    private Task Details(string text) => _fixture.Details(text);

    private string[] Visible(string text) =>
        [
            .. _fixture
                .Window.GetVisualDescendants()
                .OfType<TextBlock>()
                .Where(block => block.IsEffectivelyVisible)
                .Select(block => block.Text ?? "")
                .Where(each => each.StartsWith(text, StringComparison.Ordinal)),
        ];

    private Button Button(int column) => Header.Children.OfType<Button>().ElementAt(column);

    private Divider[] Dividers() =>
        [.. _fixture.Tab.Panes.Children.OfType<Divider>().Where(each => each.IsVisible)];

    private void Click(RowPanel panel, int index) => _fixture.Click(Line(panel, index), 90, 14);

    private static RowView Line(RowPanel panel, int index) =>
        panel.Lines.First(line => line.Index == index);

    private Rect Place(Control control) =>
        new(control.TranslatePoint(default, _fixture.Window)!.Value, control.Bounds.Size);
}
