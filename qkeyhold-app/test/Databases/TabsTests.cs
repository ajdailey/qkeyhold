using QKeyhold.App.Command;
using QKeyhold.App.Config;
using QKeyhold.App.I18n;
using QKeyhold.App.View;

namespace QKeyhold.App.Tests.Databases;

/// <summary>Tabs, recent files, layout and what the commands of the window do with them.</summary>
public sealed class TabsTests : DatabaseTest
{
    [Fact]
    public void Another_file_before_the_first_unlock_takes_the_place_of_the_first()
    {
        Choose(PathOf("a.kdbx"));
        Tab.Type("mock-typed");
        var first = Tab;

        Choose(PathOf("b.kdbx"));

        Assert.Equal("b", Assert.Single(View.Tabs).Header!.Name);
        Assert.False(first.HasTyped);
    }

    [Fact]
    public void An_open_or_locked_database_keeps_its_tab()
    {
        Open(Write("a.kdbx", Entry("One")));
        Open(Write("b.kdbx", Entry("Two")));
        Window.Choose(CommandId.Lock);

        Choose(PathOf("c.kdbx"));

        Assert.Equal(["a", "b", "c"], View.Tabs.Select(tab => tab.Header!.Name));
        Assert.Equal(
            [TabState.Open, TabState.Locked, TabState.Locked],
            View.Tabs.Select(tab => tab.Header!.State)
        );
    }

    [Fact]
    public void One_file_can_be_open_twice()
    {
        var path = Write("a.kdbx", Entry("One"));

        Open(path);
        Open(path);

        Assert.All(View.Tabs, tab => Assert.Equal(["One"], tab.Titles));
        Assert.Equal(2, View.Tabs.Count);
        Assert.Single(View.Recent);
    }

    [Fact]
    public void The_tab_commands_go_around()
    {
        string[] names = ["a.kdbx", "b.kdbx", "c.kdbx"];
        foreach (var name in names)
        {
            Open(Write(name, Entry(name)));
        }

        Window.Choose(CommandId.NextTab);
        Assert.Equal("a.kdbx - QKeyhold", Window.Title);
        Window.Choose(CommandId.PreviousTab);
        Assert.Equal("c", Tab.Header!.Name);
        View.Click(View.Tabs[1]);
        Assert.Equal("b.kdbx - QKeyhold", Window.Title);
        Window.Choose(CommandId.CloseTab);
        Assert.Equal("c", Tab.Header!.Name);
        Window.Choose(CommandId.CloseTab);
        Assert.Equal("a", Tab.Header!.Name);
        Window.Choose(CommandId.CloseTab);
        Assert.Empty(View.Tabs);
        Window.Choose(CommandId.CloseTab);
        Window.Choose(CommandId.NextTab);
    }

    [Fact]
    public void A_command_is_enabled_only_where_it_does_something()
    {
        CommandId[] all =
        [
            CommandId.CloseTab,
            CommandId.Lock,
            CommandId.LockAll,
            CommandId.NextTab,
            CommandId.PreviousTab,
        ];
        Assert.Empty(Enabled());
        Choose(Write("a.kdbx", Entry("One")));
        Assert.Equal([CommandId.CloseTab], Enabled());
        StartUnlock();
        Assert.Equal([CommandId.CloseTab, CommandId.Lock, CommandId.LockAll], Enabled());
        RunUntil(TabState.Open);
        Open(Write("b.kdbx", Entry("Two")));
        Assert.Equal(all, Enabled());
        Window.Choose(CommandId.Lock);
        Assert.Equal(all.Except([CommandId.Lock]), Enabled());
        Window.Choose(CommandId.LockAll);
        Assert.Equal(Messages.Get(UiText.NoticeAllLocked), Window.Notice);
        Assert.Equal(all.Except([CommandId.Lock, CommandId.LockAll]), Enabled());

        IEnumerable<CommandId> Enabled() => all.Where(command => View.Enabled[command]);
    }

    [Fact]
    public async Task Recent_files_survive_a_restart_and_name_the_folder_of_equal_names()
    {
        Directory.CreateDirectory(PathOf("one"));
        Directory.CreateDirectory(PathOf("two"));
        string[] names =
        [
            Path.Combine("one", "same.kdbx"),
            Path.Combine("two", "same.kdbx"),
            "other.kdbx",
        ];
        foreach (var name in names)
        {
            Open(Write(name, Entry("One")));
        }
        Open(PathOf(names[0]));
        await SavedAsync(names[0], names[2], names[1]);

        Restart();

        Assert.Equal(
            [
                new RecentFile("same.kdbx", PathOf("one")),
                new RecentFile("other.kdbx", null),
                new RecentFile("same.kdbx", PathOf("two")),
            ],
            View.Recent
        );
        View.ChooseRecent(1);
        Assert.Equal("Unlock other.kdbx", Tab.Form!.Title);
        View.ChooseRecent(9);
        View.ChooseRecent(-1);
        Assert.Single(View.Tabs);
    }

    [Fact]
    public void The_list_of_recent_files_has_an_end()
    {
        for (var i = 0; i <= SettingsStore.MostRecent; i++)
        {
            Open(Write($"{i}.kdbx", Entry("One")));
        }

        Assert.Equal(SettingsStore.MostRecent, View.Recent.Count);
        Assert.Equal("10.kdbx", View.Recent[0].Name);
        Assert.DoesNotContain(View.Recent, file => file.Name == "0.kdbx");
    }

    [Fact]
    public void A_path_that_can_hold_no_database_gives_a_notice()
    {
        Choose("relative.kdbx");

        Assert.Empty(View.Tabs);
        Assert.Equal(Messages.Get(UiText.NoticeNotAPlace), Window.Notice);
    }

    [Fact]
    public async Task The_layout_applies_at_once_and_is_kept()
    {
        Assert.Equal(new LayoutSettings(), View.Layout);
        Assert.True(Window.Marks[CommandId.DetailsRight]);

        Window.Choose(CommandId.DetailsBelow);
        View.ChangeLayout(View.Layout! with { GroupsWidth = 300, ChangedWidth = 0 });

        Assert.Equal(DetailsPlace.Below, View.Layout!.Details);
        Assert.Equal(
            (false, true),
            (Window.Marks[CommandId.DetailsRight], Window.Marks[CommandId.DetailsBelow])
        );
        await Wait.Until(() => Services.App.Settings.Current.Layout.GroupsWidth == 300);
        Restart();
        Assert.Equal(
            new LayoutSettings(DetailsPlace.Below, 300) { ChangedWidth = LayoutSettings.Smallest },
            View.Layout
        );
    }

    /// <summary>A name from the file system can hold characters that turn a text around.</summary>
    [Fact]
    public void The_name_of_a_file_is_shown_clean()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no such name.");
        Open(Write("a\u202eb\n.kdbx", Entry("One")));

        Assert.Equal("ab", Tab.Header!.Name);
        Assert.Equal("Unlock ab .kdbx", Tab.Form!.Title);
        Assert.Equal("ab .kdbx", Assert.Single(View.Recent).Name);
    }

    private void Restart()
    {
        Window.CloseNow();
        Services.App.Settings.Load();
        Start();
    }

    /// <summary>Waits until the settings have exactly these files: the newest alone can be right too early.</summary>
    private Task SavedAsync(params string[] names) =>
        Wait.Until(() => Services.App.Settings.Current.Recent.SequenceEqual(names.Select(PathOf)));
}
