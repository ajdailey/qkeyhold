using System.Globalization;
using QKeyhold.App.View;

namespace QKeyhold.App.Tests.Databases;

/// <summary>Tree, table and details of an open database.</summary>
public sealed class BrowseTests : DatabaseTest
{
    private const string _bin = "BQAAAAAAAAAAAAAAAAAAAA==";

    [Fact]
    public void The_root_group_lists_everything_but_the_bin()
    {
        OpenTree();

        Assert.Equal(["Root", "-Mail", "-Web", "-Bin"], Tab.GroupNames);
        Assert.Equal((0, 4), (Tab.SelectedGroup, Tab.Groups![0].Count));
        Assert.Equal(["apple", "Banana", "cherry", "Date"], Tab.Titles);
        Assert.Null(Tab.SelectedEntry);
        var web = Tab.Groups[2];
        Assert.Equal((2, true, false, 1), (web.Count, web.HasGroups, web.IsExpanded, web.Icon));
        Assert.Equal((true, 43, 1), (Tab.Groups[3].IsBin, Tab.Groups[3].Icon, Tab.Groups[3].Count));
        Assert.Equal(StandardIcon.Folder, Tab.Groups[1].Icon);
    }

    [Fact]
    public void A_group_lists_its_subgroups_and_the_bin_what_is_in_it()
    {
        OpenTree();

        Tab.SelectGroup(2);
        Assert.Equal(["Banana", "cherry"], Tab.Titles);
        Tab.SelectGroup(3);
        Assert.Equal(["thrown"], Tab.Titles);
        Tab.SelectGroup(7);
        Assert.Equal(["thrown"], Tab.Titles);
    }

    [Fact]
    public void Closing_a_group_selects_it_in_place_of_one_inside()
    {
        OpenTree();
        Tab.ToggleGroup(2);
        Assert.Equal(["Root", "-Mail", "-Web", "--Shops", "-Bin"], Tab.GroupNames);
        Assert.True(Tab.Groups![2].IsExpanded);
        Tab.SelectGroup(3);
        Assert.Equal(["cherry"], Tab.Titles);

        Tab.ToggleGroup(2);

        Assert.Equal(2, Tab.SelectedGroup);
        Assert.Equal(["Banana", "cherry"], Tab.Titles);
        Tab.ToggleGroup(0);
        Assert.Equal(["Root"], Tab.GroupNames);
        Assert.Equal(4, Tab.Titles.Length);
        // A group without subgroups stays as it is.
        Tab.ToggleGroup(0);
        Tab.ToggleGroup(1);
        Assert.Equal(["Root", "-Mail", "-Web", "-Bin"], Tab.GroupNames);
    }

    [Fact]
    public void Leaving_a_group_selects_the_one_it_is_in()
    {
        OpenTree();
        Tab.ToggleGroup(2);
        Tab.SelectGroup(3);

        Tab.LeaveGroup(3);
        Assert.Equal(2, Tab.SelectedGroup);
        Assert.Equal(["Banana", "cherry"], Tab.Titles);
        Tab.LeaveGroup(2);
        Assert.Equal(0, Tab.SelectedGroup);
        Assert.Equal(4, Tab.Titles.Length);
        // The root is in none, and a row that is gone has none.
        Tab.Calls.Clear();
        Tab.LeaveGroup(0);
        Tab.LeaveGroup(99);
        Assert.Empty(Tab.Calls);
    }

    [Fact]
    public void A_column_sorts_and_turns_around_with_empty_ones_last()
    {
        OpenTree();

        SortBy(EntryColumn.UserName);
        Assert.Equal(["Date", "cherry", "Banana", "apple"], Tab.Titles);
        SortBy(EntryColumn.UserName);
        Assert.Equal(new EntryOrder(EntryColumn.UserName, IsDescending: true), Tab.Order);
        Assert.Equal(["Banana", "cherry", "Date", "apple"], Tab.Titles);
        SortBy(EntryColumn.Changed);
        Assert.Equal(["cherry", "Banana", "apple", "Date"], Tab.Titles);
        Tab.SelectGroup(2);
        Assert.Equal(["cherry", "Banana"], Tab.Titles);
    }

    /// <summary>Only the order asked for last shows, and a third click counts from there.</summary>
    [Fact]
    public void Of_several_orders_the_last_one_shows()
    {
        OpenTree();
        Tab.Calls.Clear();

        Tab.Sort(EntryColumn.Address);
        Tab.Sort(EntryColumn.Changed);
        Tab.Sort(EntryColumn.Changed);
        Services.Ui.RunUntil(() => Tab.Calls.Count > 0);
        Services.Ui.RunUntil(() => !Window.Busy[^1]);

        Assert.Equal(new EntryOrder(EntryColumn.Changed, IsDescending: true), Tab.Order);
        Assert.Equal([nameof(IDatabaseView.ShowEntries)], Tab.Calls);
    }

    [Fact]
    public void The_selected_entry_stays_selected_where_it_is_listed()
    {
        OpenTree();
        Read(1);
        Assert.Equal("Banana", Tab.Details!.Title.Text);

        SortBy(EntryColumn.UserName);
        Assert.Equal(2, Tab.SelectedEntry);
        Tab.SelectGroup(2);
        Assert.Equal(1, Tab.SelectedEntry);
        Assert.NotNull(Tab.Details);
        Tab.SelectGroup(1);
        Assert.Null(Tab.SelectedEntry);
        Assert.Null(Tab.Details);
    }

    /// <summary>Of two clicks the first one's details must never stand beside the second entry.</summary>
    [Fact]
    public void Of_two_clicks_the_second_entry_shows()
    {
        OpenTree();
        for (var round = 0; round < 20; round++)
        {
            Read(0);
            Tab.SelectEntry(1);
            Assert.Null(Tab.Details);

            Tab.SelectEntry(2);
            Services.Ui.RunUntil(() => Tab.Details is not null);

            Assert.Equal("cherry", Tab.Details!.Title.Text);
            Services.Ui.RunUntil(() => !Window.Busy[^1]);
            Assert.Equal("cherry", Tab.Details.Title.Text);
        }
    }

    [Fact]
    public void A_row_and_the_details_show_what_the_file_has()
    {
        var more =
            "<IconID>19</IconID><Tags>mail;daily,x</Tags><Times>"
            + "<LastModificationTime>2026-12-17T16:00:00Z</LastModificationTime>"
            + "<Expires>True</Expires><ExpiryTime>2026-12-31T12:00:00Z</ExpiryTime></Times>"
            + Field("Notes", "one\ntwo")
            + Field("Password", "{p:mock-password}", isProtected: true)
            + Field("Pin", "{p:1234}", isProtected: true)
            + Field("Number", "5678");
        Open(
            Write(
                "mock.kdbx",
                Entry("Mail", "alex", "https://u:p@mail.example.com/inbox?x=1", more)
            )
        );

        var row = Tab.Entries![0];
        // 16:00 in UTC is the next day in the time zone of the user.
        Assert.Equal(
            ("Mail", "alex", "mail.example.com", "2026-12-18", 19, true),
            (
                row.Title.Text,
                row.UserName.Text,
                row.Address.Text,
                row.Changed,
                row.Icon,
                row.IsExpired
            )
        );
        Read(0);
        var details = Tab.Details!;
        Assert.Equal("https://u:p@mail.example.com/inbox?x=1", details.Address.Text);
        Assert.Equal("one\ntwo", details.Notes.Text);
        Assert.Equal(["mail", "daily", "x"], details.Tags.Select(tag => tag.Text));
        Assert.Equal(("2026-12-31", true), (details.Expires, details.IsExpired));
        Assert.True(details.HasPassword);
        Assert.Equal(
            [("Pin", true), ("Number", false)],
            details.Fields.Select(field => (field.Name.Text, field.Value.IsHidden))
        );
        Assert.Empty(details.More);
    }

    /// <summary>A group in it without a name stays without one.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("<Name> </Name>")]
    public void A_root_group_without_a_name_has_that_of_the_file(string name)
    {
        Open(Write("my file.kdbx", name + Group("", "")));

        Assert.Equal(["my file.kdbx", "-"], Tab.GroupNames);
    }

    [Fact]
    public void An_entry_expires_at_its_moment()
    {
        Clock.Now = new(2026, 12, 31, 11, 59, 59, TimeSpan.Zero);
        Open(
            Write(
                "mock.kdbx",
                Entry(
                    "One",
                    more: "<Times><Expires>True</Expires><ExpiryTime>2026-12-31T12:00:00Z</ExpiryTime></Times>"
                )
            )
        );
        Assert.False(Tab.Entries![0].IsExpired);

        Clock.Now += TimeSpan.FromSeconds(1);

        Assert.True(Tab.Entries[0].IsExpired);
    }

    /// <summary>Eight dots whatever the length, and no other sign of the value.</summary>
    [Fact]
    public void What_the_file_protects_shows_as_eight_dots()
    {
        Open(
            Write(
                "mock.kdbx",
                $"<Entry>{Id()}{Field("Title", "One")}{Field("UserName", "{p:zz}", true)}"
                    + $"{Field("Notes", "{p:long mock notes}", true)}</Entry>"
                    + $"<Entry>{Id()}{Field("Title", "Two")}{Field("UserName", "{p:a}", true)}</Entry>"
            )
        );

        Assert.All([0, 1], i => Assert.Same(ShownText.Hidden, Tab.Entries![i].UserName));
        Assert.Equal("\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf", ShownText.Hidden.Text);
        // The order of the hidden ones is that of the file and tells nothing.
        SortBy(EntryColumn.UserName);
        Assert.Equal(["One", "Two"], Tab.Titles);
        SortBy(EntryColumn.UserName);
        Assert.Equal(["One", "Two"], Tab.Titles);
        Read(0);
        Assert.Same(ShownText.Hidden, Tab.Details!.Notes);
        Assert.Same(ShownText.Hidden, Tab.Details.UserName);
        Assert.False(Tab.Details.HasPassword);
    }

    [Fact]
    public void A_protected_title_shows_and_sorts_like_any_other()
    {
        Open(
            Write(
                "mock.kdbx",
                $"<Entry>{Id()}{Field("Title", "{p:cherry}", true)}</Entry>"
                    + Entry("banana")
                    + $"<Entry>{Id()}{Field("Title", "{p:apple}", true)}</Entry>"
            )
        );

        Assert.Equal(["apple", "banana", "cherry"], Tab.Titles);
        Assert.False(Tab.Entries![0].Title.IsHidden);
        SortBy(EntryColumn.Title);
        Assert.Equal(["cherry", "banana", "apple"], Tab.Titles);
        Read(0);
        Assert.Equal("cherry", Tab.Details!.Title.Text);
        Assert.Equal(("", false), (Tab.Details.UserName.Text, Tab.Details.UserName.IsHidden));
    }

    [Fact]
    public void Entries_that_differ_in_hidden_characters_show_that_they_differ()
    {
        string[] titles = ["Bank", "Ba\u200bnk", "Ban\u200bk", "Ba\u200cnk", "Bank\u00a0", "Bank "];
        Open(Write("mock.kdbx", string.Concat(titles.Select(title => Entry(title)))));

        var shown = Enumerable.Range(0, titles.Length).Select(i => Tab.Entries![i].Title).ToList();

        Assert.All(shown, title => Assert.Equal("Bank", title.Text));
        Assert.Equal(titles.Length, shown.Select(title => title.Marked).Distinct().Count());
        Assert.Single(shown, title => title.Marked is null);
        Assert.Contains(shown, title => title.Marked == "Ba[U+200B]nk");
    }

    [Fact]
    public void The_language_of_the_user_decides_the_order()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sv-SE");
            Open(Write("mock.kdbx", Entry("\u00e4") + Entry("z") + Entry("a")));
            Assert.Equal(["a", "z", "\u00e4"], Tab.Titles);
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            SortBy(EntryColumn.Title);
            SortBy(EntryColumn.Title);
            Assert.Equal(["a", "\u00e4", "z"], Tab.Titles);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    private void OpenTree() =>
        Open(
            Write(
                "mock.kdbx",
                "<Name>Root</Name>"
                    + Dated("Date", "a", 1)
                    + Group("Mail", Dated("apple", "", 2))
                    + Group(
                        "Web",
                        Dated("Banana", "c", 3) + Group("Shops", Dated("cherry", "b", 4)),
                        "<IconID>1</IconID>"
                    )
                    + $"<Group><UUID>{_bin}</UUID><Name>Bin</Name><IconID>43</IconID>"
                    + $"{Dated("thrown", "", 5)}</Group>",
                $"<RecycleBinUUID>{_bin}</RecycleBinUUID>"
            )
        );

    /// <summary>The later an entry comes in the file, the older it is.</summary>
    private static string Dated(string title, string userName, int age) =>
        Entry(
            title,
            userName,
            more: "<Times><LastModificationTime>"
                + $"{(title == "Date" ? 2027 : 2026 - age)}-01-01T00:00:00Z"
                + "</LastModificationTime></Times>"
        );

    private void SortBy(EntryColumn column)
    {
        Tab.Calls.Clear();
        Tab.Sort(column);
        Services.Ui.RunUntil(() => Tab.Calls.Count > 0);
        Services.Ui.RunUntil(() => !Window.Busy[^1]);
    }

    private void Read(int row)
    {
        Tab.SelectEntry(row);
        Services.Ui.RunUntil(() => Tab.Details is not null);
        Services.Ui.RunUntil(() => !Window.Busy[^1]);
    }
}
