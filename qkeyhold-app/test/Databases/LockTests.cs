using QKeyhold.App.Command;
using QKeyhold.App.I18n;
using QKeyhold.App.View;

namespace QKeyhold.App.Tests.Databases;

/// <summary>
/// What a lock leaves: nothing in the view, nothing in the memory of the database, and no result that comes
/// later.
/// </summary>
public sealed class LockTests : DatabaseTest
{
    /// <summary>The rounds of each race. The hooks place the lock; the rounds vary what follows it.</summary>
    private const int _rounds = 20;

    private string? _path;

    private string Path =>
        _path ??= Write(
            "mock.kdbx",
            Entry("One", "mock-user", "https://example.invalid", Field("Notes", "mock-notes"))
                + Group("Sub", Entry("Two"))
        );

    [Fact]
    public async Task A_lock_empties_the_view_from_the_details_on_and_clears_the_database()
    {
        Open(Path);
        ReadFirst();
        var (tab, rows, groups) = (Tab, Tab.Entries!, Tab.Groups!);
        tab.Calls.Clear();

        Window.Choose(CommandId.Lock);

        Assert.Equal(
            [
                "ClearDetails",
                "ClearEntries",
                "ClearGroups",
                "ClearSearch",
                "ClearPassword",
                "CloseQuestion",
                "SetHeader",
                "ShowUnlock",
            ],
            tab.Calls
        );
        Assert.Equal((0, 0), (rows.Count, groups.Count));
        Assert.Same(EntryRow.Empty, rows[0]);
        Assert.Same(GroupRow.Empty, groups[0]);
        Assert.Equal(new TabHeader("mock", PathOf(""), TabState.Locked, true), tab.Header);
        Assert.Equal("mock.kdbx is locked", tab.Form!.Title);
        Assert.Equal(Messages.Get(UiText.NoticeLocked), Window.Notice);
        await ClearedAsync();
        Unlock();
        Assert.Equal(["One", "Two"], tab.Titles);
        Assert.Null(tab.Details);
        // It does not say any more that the database is locked.
        Assert.Equal("", Window.Notice);
    }

    [Fact]
    public async Task What_the_view_still_sends_after_a_lock_does_nothing()
    {
        Open(Path);
        Window.Choose(CommandId.Lock);
        await ClearedAsync();
        Tab.Calls.Clear();

        Tab.SelectGroup(0);
        Tab.ToggleGroup(0);
        Tab.SelectEntry(0);
        Tab.Sort(EntryColumn.Address);
        Tab.Cancel();

        Assert.Empty(Tab.Calls);
    }

    /// <summary>A view that fails must not keep the rest of a database on the screen or in memory.</summary>
    [Theory]
    [InlineData(nameof(IDatabaseView.ClearDetails))]
    [InlineData(nameof(IDatabaseView.ClearEntries))]
    [InlineData(nameof(IDatabaseView.ClearGroups))]
    [InlineData(nameof(IDatabaseView.ClearSearch))]
    [InlineData(nameof(IDatabaseView.ClearPassword))]
    [InlineData(nameof(IDatabaseView.CloseQuestion))]
    [InlineData(nameof(IDatabaseView.SetHeader))]
    public async Task A_step_that_fails_stops_neither_the_others_nor_the_other_tabs(string step)
    {
        Open(Path);
        var first = Tab;
        Open(Write("other.kdbx", Entry("Three")));
        var second = Tab;
        first.Fails.Add(step);
        first.Calls.Clear();

        Window.Choose(CommandId.LockAll);

        string[] steps =
        [
            "ClearDetails",
            "ClearEntries",
            "ClearGroups",
            "ClearSearch",
            "ClearPassword",
        ];
        Assert.Equal(steps, first.Calls.Intersect(steps));
        Assert.Equal(TabState.Locked, second.Header!.State);
        await ClearedAsync();
        var log = string.Join('\n', Services.App.Recent.Snapshot());
        Assert.Contains("failed: InvalidOperationException", log, StringComparison.Ordinal);
        Assert.DoesNotContain("private", log, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("derive")]
    [InlineData("list")]
    [InlineData("sort")]
    public async Task A_lock_while_the_database_opens_leaves_an_empty_form(string moment)
    {
        for (var round = 0; round < _rounds; round++)
        {
            using var reached = new ManualResetEventSlim();
            using var goOn = new ManualResetEventSlim();
            Hook(moment, () => Hold(reached, goOn));
            if (round == 0)
            {
                Choose(Path);
            }
            StartUnlock();
            Assert.True(reached.Wait(TestSettings.Bound, Cancel));
            Tab.Calls.Clear();

            Window.Choose(CommandId.Lock);
            goOn.Set();

            await SettleAsync();
            Assert.DoesNotContain(nameof(IDatabaseView.ShowDatabase), Tab.Calls);
            Assert.DoesNotContain(nameof(IDatabaseView.ShowEntries), Tab.Calls);
            Assert.Equal((TabState.Locked, false), (Tab.Header!.State, Tab.Form!.IsWorking));
            Hook(moment, null);
        }
        Unlock();
        Assert.Equal(["One", "Two"], Tab.Titles);
    }

    /// <summary>The result waits for the UI thread already when the lock comes.</summary>
    [Fact]
    public async Task A_result_that_waits_is_cleared_by_the_lock()
    {
        Choose(Path);
        for (var round = 0; round < _rounds; round++)
        {
            StartUnlock();
            await Wait.Until(() => Services.Ui.Waiting > 0);
            Assert.False(Reader.IsCleared);

            Window.Choose(CommandId.Lock);

            // Before the late result runs, and so also when it never does.
            await ClearedAsync();
            await SettleAsync();
            Assert.Equal(TabState.Locked, Tab.Header!.State);
            Assert.Null(Tab.Entries);
        }
    }

    [Fact]
    public async Task A_lock_while_an_entry_is_read_shows_no_details()
    {
        Choose(Path);
        for (var round = 0; round < _rounds; round++)
        {
            Unlock();
            using var reached = new ManualResetEventSlim();
            using var goOn = new ManualResetEventSlim();
            Reader.BeforeDescribe = () => Hold(reached, goOn);
            Tab.SelectEntry(0);
            Assert.True(reached.Wait(TestSettings.Bound, Cancel));

            Window.Choose(CommandId.Lock);
            goOn.Set();

            await ClearedAsync();
            await SettleAsync();
            Assert.Null(Tab.Details);
            Assert.DoesNotContain(
                "failed",
                string.Join('\n', Services.App.Recent.Snapshot()),
                StringComparison.Ordinal
            );
            Reader.BeforeDescribe = null;
        }
    }

    [Fact]
    public async Task A_lock_while_the_table_is_sorted_shows_no_entries()
    {
        Choose(Path);
        var test = Environment.CurrentManagedThreadId;
        for (var round = 0; round < _rounds; round++)
        {
            Unlock();
            using var reached = new ManualResetEventSlim();
            using var goOn = new ManualResetEventSlim();
            test = Environment.CurrentManagedThreadId;
            Reader.BeforeEntries = () =>
            {
                if (Environment.CurrentManagedThreadId != test)
                {
                    Hold(reached, goOn);
                }
            };
            Tab.Sort(EntryColumn.UserName);
            Assert.True(reached.Wait(TestSettings.Bound, Cancel));

            Window.Choose(CommandId.Lock);
            goOn.Set();
            Reader.BeforeEntries = null;

            await ClearedAsync();
            await SettleAsync();
            Assert.Null(Tab.Entries);
        }
    }

    [Fact]
    public async Task Closing_the_window_during_an_unlock_clears_everything()
    {
        for (var round = 0; round < _rounds; round++)
        {
            Start();
            Choose(Path);
            StartUnlock();
            if (round % 2 == 0)
            {
                await Wait.Until(() => Services.Ui.Waiting > 0);
            }

            // As the system does it: without a request, and nothing runs on the UI thread any more.
            Window.CloseNow();

            await ClearedAsync();
            Assert.Null(View.Tabs[0].Entries);
            Assert.False(View.Tabs[0].HasTyped);
            await SettleAsync();
        }
    }

    [Fact]
    public async Task A_request_to_close_clears_the_tabs_before_the_window_goes()
    {
        Open(Path);
        var tab = Tab;
        ReadFirst();
        var wasEmpty = false;
        Window.Closing = () => wasEmpty = tab is { Details: null, Entries: null, Groups: null };

        Window.RequestClose();

        Assert.True(Window.IsClosed && wasEmpty);
        await ClearedAsync();
    }

    [Fact]
    public async Task A_closed_tab_is_cleared_before_it_goes()
    {
        Open(Path);
        var tab = Tab;
        tab.Calls.Clear();

        View.RequestClose(tab);

        Assert.Equal("ClearDetails", tab.Calls[0]);
        Assert.Empty(View.Tabs);
        Assert.Equal("QKeyhold", Window.Title);
        await ClearedAsync();
    }

    /// <summary>An unlock right after a lock waits for the end of the session before.</summary>
    [Fact]
    public void An_unlock_can_follow_a_lock_at_once()
    {
        Open(Path);
        for (var round = 0; round < _rounds; round++)
        {
            Window.Choose(CommandId.Lock);
            Unlock();
            Assert.Equal(["One", "Two"], Tab.Titles);
        }
    }

    /// <summary>
    /// The next unlock looks for files that the session before still holds, so it waits, and Cancel ends the
    /// wait.
    /// </summary>
    [Fact]
    public void An_unlock_waits_for_the_end_of_the_session_before()
    {
        Open(Path);
        using var reached = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        Reader.BeforeEnd = () => Hold(reached, goOn);
        var opened = 0;
        Reader.BeforeOpen = _ => Interlocked.Increment(ref opened);
        Window.Choose(CommandId.Lock);
        Assert.True(reached.Wait(TestSettings.Bound, Cancel));

        StartUnlock();
        Tab.Cancel();
        Services.Ui.RunUntil(() => !Window.Busy[^1]);
        Assert.Equal(0, opened);
        StartUnlock();
        // Another database does not wait.
        Open(Write("other.kdbx", Entry("Three")));
        Assert.Equal(1, opened);
        View.Click(View.Tabs[0]);
        Assert.Equal(TabState.Unlocking, Tab.Header!.State);

        Reader.BeforeEnd = null;
        goOn.Set();
        RunUntil(TabState.Open);
        Assert.Equal(["One", "Two"], Tab.Titles);
    }

    /// <summary>Waits until a worker may go on. A lock must not wait for it.</summary>
    private static void Hold(ManualResetEventSlim reached, ManualResetEventSlim goOn)
    {
        reached.Set();
        Assert.True(goOn.Wait(TestSettings.Bound), "The test did not go on");
    }

    private void Hook(string moment, Action? hook)
    {
        var test = Environment.CurrentManagedThreadId;
        switch (moment)
        {
            case "derive":
                Reader.BeforeOpen = hook is null ? null : _ => hook();
                break;
            case "list":
                Reader.BeforeList = hook;
                break;
            default:
                Reader.BeforeEntries = hook is null
                    ? null
                    : () =>
                    {
                        if (Environment.CurrentManagedThreadId != test)
                        {
                            hook();
                        }
                    };
                break;
        }
    }

    private void ReadFirst()
    {
        Tab.SelectEntry(0);
        Services.Ui.RunUntil(() => Tab.Details is not null);
    }

    /// <summary>Runs what the workers have posted until none is at work: the busy cursor is off then.</summary>
    private async Task SettleAsync()
    {
        var busy = Window.Busy;
        if (!Window.IsClosed)
        {
            Services.Ui.RunUntil(() => busy.Count == 0 || !busy[^1]);
        }
        await ClearedAsync();
        while (Services.Ui.TryRunNext())
        {
            // Everything posted runs, also what comes too late.
        }
    }
}
