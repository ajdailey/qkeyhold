using QKeyhold.App.Command;
using QKeyhold.App.Config;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.App.Tests.Databases;

/// <summary>Locks that come by themselves, with a clock and a session of the test alone.</summary>
public sealed class AutoLockTests : DatabaseTest
{
    private static readonly TimeSpan _limit = TimeSpan.FromMinutes(10);

    private readonly TimerClock _timers;

    public AutoLockTests()
        : this(new TimerClock()) { }

    private AutoLockTests(TimerClock timers)
        : base(timers) => _timers = timers;

    [Fact]
    public async Task Ten_minutes_without_input_lock_every_tab()
    {
        Open(Write("one.kdbx", Entry("One")));
        var one = Tab;
        Open(Write("two.kdbx", Entry("Two")));
        Assert.True(Window.Use());

        await PassAsync(_limit - TimeSpan.FromSeconds(1));
        Assert.Equal(TabState.Open, Tab.Header!.State);
        await PassAsync(TimeSpan.FromSeconds(1));
        RunUntil(TabState.Locked);

        Assert.Equal(TabState.Locked, one.Header!.State);
        Assert.Equal(Messages.Get(UiText.NoticeLockedIdle), Window.Notice);
        await ClearedAsync();
    }

    [Fact]
    public async Task Input_starts_the_time_again()
    {
        Open(Write("mock.kdbx", Entry("One")));
        for (var i = 0; i < 3; i++)
        {
            await PassAsync(_limit - TimeSpan.FromSeconds(1));
            Assert.True(Window.Use());
        }

        Assert.Equal(TabState.Open, Tab.Header!.State);
    }

    /// <summary>The clock that measures stood still, and the first key comes before the worker looks.</summary>
    [Fact]
    public void After_a_long_sleep_the_first_input_locks_and_has_no_effect()
    {
        Open(Write("mock.kdbx", Entry("One")));
        Clock.Slept = _limit;

        Assert.False(Window.Use());

        Assert.Equal(TabState.Locked, Tab.Header!.State);
        Assert.Null(Tab.Entries);
        Assert.True(Window.Use());
    }

    [Fact]
    public void After_a_long_sleep_the_wake_locks_too()
    {
        Open(Write("mock.kdbx", Entry("One")));
        Prefer(new PrivacySettings(LocksOnSleep: false));
        Watch.Tell(DesktopChange.Sleeps);
        Assert.Equal(TabState.Open, Tab.Header!.State);
        Clock.Slept = _limit;

        Watch.Tell(DesktopChange.Wakes);

        Assert.Equal(TabState.Locked, Tab.Header!.State);
    }

    /// <summary>Without a wake and without input the worker sees the time within a second.</summary>
    [Fact]
    public async Task After_a_long_sleep_the_worker_locks()
    {
        Open(Write("mock.kdbx", Entry("One")));
        Clock.Slept = _limit;

        await PassAsync(TimeSpan.FromSeconds(1));

        RunUntil(TabState.Locked);
    }

    /// <summary>A clock of the day that is set back must not keep a database open.</summary>
    [Fact]
    public async Task The_clock_of_the_day_can_go_back()
    {
        Open(Write("mock.kdbx", Entry("One")));
        Clock.Slept = TimeSpan.FromDays(-1);

        await PassAsync(_limit);

        RunUntil(TabState.Locked);
    }

    [Theory]
    [InlineData(DesktopChange.Sleeps, UiText.NoticeLockedSleep)]
    [InlineData(DesktopChange.Locks, UiText.NoticeLockedSession)]
    public async Task The_system_is_answered_once_the_memory_is_cleared(
        DesktopChange change,
        UiText notice
    )
    {
        Open(Write("mock.kdbx", Entry("One")));
        var wasCleared = false;
        Watch.Answering = () => wasCleared = Reader.IsCleared;
        // An answer that does not wait comes in this time. One that waits comes after it.
        Reader.BeforeEnd = () =>
            SpinWait.SpinUntil(() => Watch.Answered > 0, TimeSpan.FromMilliseconds(300));

        Watch.Tell(change);

        Assert.Equal(TabState.Locked, Tab.Header!.State);
        Assert.Equal(Messages.Get(notice), Window.Notice);
        await Wait.Until(() => Watch.Answered == 1);
        Assert.True(wasCleared);
    }

    [Fact]
    public async Task Preferences_switch_each_lock_off()
    {
        Open(Write("mock.kdbx", Entry("One")));
        Prefer(new PrivacySettings(IdleMinutes: 0, LocksOnSleep: false, LocksWithSession: false));

        Watch.Tell(DesktopChange.Sleeps);
        Watch.Tell(DesktopChange.Locks);
        Clock.Slept = TimeSpan.FromDays(2);
        Watch.Tell(DesktopChange.Wakes);
        await PassAsync(TimeSpan.FromSeconds(1));
        Assert.True(Window.Use());

        Assert.Equal(TabState.Open, Tab.Header!.State);
        await Wait.Until(() => Watch.Answered == 3);
        // They count from the moment they are chosen, and a new start has them.
        Prefer(new PrivacySettings(IdleMinutes: 1));
        Clock.Slept += TimeSpan.FromMinutes(1);
        Assert.False(Window.Use());
        await Wait.Until(() => Services.App.Settings.Current.Privacy.IdleMinutes == 1);
    }

    [Fact]
    public void An_unlock_that_runs_a_question_and_what_was_typed_end_too()
    {
        Choose(Write("mock.kdbx", Entry("One")));
        StartUnlock();
        Watch.Tell(DesktopChange.Locks);
        Assert.Equal(TabState.Locked, Tab.Header!.State);
        Assert.False(Tab.Form!.IsWorking);
        Assert.Equal(1, View.Dropped);

        Tab.Ask(new QuestionForm("mock", UiText.ButtonGoOn, UiText.ButtonCancel), _ => { });
        Tab.Type("typed");
        Watch.Tell(DesktopChange.Locks);

        Assert.Null(Tab.Question);
        Assert.False(Tab.HasTyped);
    }

    [Fact]
    public void What_the_system_does_not_tell_is_in_the_log_once()
    {
        Watch.Miss(DesktopChange.Sleeps);

        var line = Assert.Single(Services.App.Recent.Snapshot());
        Assert.Contains("does not tell when it sleeps", line, StringComparison.Ordinal);

        Watch.Miss(DesktopChange.Sleeps, why: null);

        Assert.Contains(
            "INFO",
            Assert.Single(Services.App.Recent.Snapshot(), each =>
                each.Contains("tells again when it sleeps", StringComparison.Ordinal)
            ),
            StringComparison.Ordinal
        );
    }

    /// <summary>A sleep that goes on while the derivation has the password would write it to the drive.</summary>
    [Fact]
    public async Task The_sleep_waits_for_an_unlock_that_holds_the_password()
    {
        Choose(Write("mock.kdbx", Entry("One")));
        using var reached = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        var isOver = false;
        Reader.BeforeOpen = _ =>
        {
            reached.Set();
            // A derivation can go on for a while after its cancel.
            Assert.True(goOn.Wait(TestSettings.Bound, CancellationToken.None));
            isOver = true;
        };
        StartUnlock();
        Assert.True(reached.Wait(TestSettings.Bound, Cancel));
        var wasOver = false;
        Watch.Answering = () => wasOver = isOver && Reader.IsCleared;

        Watch.Tell(DesktopChange.Sleeps);
        // An answer that does not wait comes in this time.
        SpinWait.SpinUntil(() => Watch.Answered > 0, TimeSpan.FromMilliseconds(300));
        goOn.Set();

        await Wait.Until(() => Watch.Answered == 1);
        Assert.True(wasOver);
        Assert.Equal(TabState.Locked, Tab.Header!.State);
    }

    /// <summary>The database is open, and its result waits for the thread of the window.</summary>
    [Fact]
    public async Task The_sleep_waits_for_an_opened_database_that_nobody_took()
    {
        Choose(Write("mock.kdbx", Entry("One")));
        StartUnlock();
        await Wait.Until(() => Services.Ui.Waiting > 0);
        var wasCleared = false;
        Watch.Answering = () => wasCleared = Reader.IsCleared;
        Reader.BeforeDispose = () =>
            SpinWait.SpinUntil(() => Watch.Answered > 0, TimeSpan.FromMilliseconds(300));

        Watch.Tell(DesktopChange.Sleeps);

        await Wait.Until(() => Watch.Answered == 1);
        Assert.NotEmpty(Reader.Opened);
        Assert.True(wasCleared);
    }

    /// <summary>The last picture would be there at the wake.</summary>
    [Fact]
    public async Task The_sleep_waits_for_the_new_picture_but_not_for_long()
    {
        Open(Write("mock.kdbx", Entry("One")));
        var drawn = new TaskCompletionSource();
        Window.Drawn = drawn.Task;
        var wasDrawn = false;
        Watch.Answering = () => wasDrawn = drawn.Task.IsCompleted;

        Watch.Tell(DesktopChange.Sleeps);
        // An answer that does not wait comes in this time.
        SpinWait.SpinUntil(() => Watch.Answered > 0, TimeSpan.FromMilliseconds(300));
        drawn.SetResult();
        await Wait.Until(() => Watch.Answered == 1);
        Assert.True(wasDrawn);

        // A covered window can have no picture at all.
        Window.Drawn = new TaskCompletionSource().Task;
        Watch.Tell(DesktopChange.Sleeps);
        await Wait.Until(() => Watch.Answered == 2);
    }

    [Fact]
    public void A_closed_window_follows_nothing_more()
    {
        Open(Write("mock.kdbx", Entry("One")));
        Assert.True(Watch.IsFollowed);

        Window.CloseNow();

        Assert.False(Watch.IsFollowed);
        Clock.Slept = _limit;
        Assert.True(Window.Use());
    }

    /// <summary>Lets time pass in steps of the worker, which looks each second.</summary>
    private async Task PassAsync(TimeSpan time)
    {
        await Wait.Until(() => _timers.Waiting == 1);
        var rung = _timers.Rung;
        _timers.Advance(time);
        // It has looked, and waits again.
        await Wait.Until(() => _timers.Rung > rung && _timers.Waiting == 1);
    }

    private void Prefer(PrivacySettings settings)
    {
        Window.Choice = settings;
        Window.Choose(CommandId.Preferences);
    }
}
