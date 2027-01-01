using QKeyhold.App.Command;
using QKeyhold.App.Config;
using QKeyhold.App.Controller;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Core.Concurrency;

namespace QKeyhold.App.Tests.Databases;

/// <summary>Copies and shown values, with a clipboard and timers of the test alone.</summary>
public sealed class FieldTests : DatabaseTest
{
    private static readonly TimeSpan _second = TimeSpan.FromSeconds(1);

    /// <summary>The timer of the automatic lock, which looks each second.</summary>
    private const int _look = 1;

    private readonly TimerClock _timers;

    public FieldTests()
        : this(new TimerClock()) { }

    private FieldTests(TimerClock timers)
        : base(timers) => _timers = timers;

    [Theory]
    [InlineData(CommandId.CopyPassword, "mock-pass", UiText.CopiedPassword)]
    [InlineData(CommandId.CopyUserName, "mock-hidden", UiText.CopiedUserName)]
    [InlineData(CommandId.CopyAddress, "https://me:mock@example.invalid/a?b", UiText.CopiedAddress)]
    public void A_command_copies_the_whole_field(CommandId command, string expected, UiText told)
    {
        Show();

        Window.Choose(command);
        Services.Ui.RunUntil(() => Window.Countdown is not null);

        Assert.Equal(expected, Clipboard.Text);
        Assert.Equal(Messages.Get(told), View.Overlay);
        Assert.False(View.IsFailure);
        Assert.Equal(Messages.Format(UiText.StatusCopied, View.Overlay!, 15), Window.Countdown);
    }

    /// <summary>Before the details are there, and while another entry takes the selection.</summary>
    [Fact]
    public void A_copy_is_of_the_entry_that_was_selected()
    {
        Show();
        Tab.SelectEntry(1);
        Window.Choose(CommandId.CopyPassword);
        Tab.SelectEntry(0);
        Services.Ui.RunUntil(() => Window.Countdown is not null);

        Assert.Equal("other-pass", Clipboard.Text);
    }

    [Theory]
    [InlineData(EntryColumn.Title, null)]
    [InlineData(EntryColumn.UserName, "other-user")]
    [InlineData(EntryColumn.Address, "ftp://other.invalid")]
    [InlineData(EntryColumn.Changed, "2026-12-02")]
    public async Task A_cell_is_copied_but_not_the_title(EntryColumn column, string? expected)
    {
        Show();

        Tab.CopyCell(1, column);

        if (expected is null)
        {
            // A later copy is the only one that arrives.
            Tab.CopyCell(1, EntryColumn.UserName);
            expected = "other-user";
        }
        Services.Ui.RunUntil(() => Window.Countdown is not null);
        Assert.Equal(expected, Clipboard.Text);
        await ElapseAsync(0);
    }

    [Fact]
    public void Other_fields_show_their_value_unless_it_is_hidden_and_are_copied()
    {
        Show();
        var fields = Tab.Details!.Fields;
        Assert.Equal(["Code", "Plain"], fields.Select(field => field.Name.Text));
        Assert.Equal([true, false], fields.Select(field => field.Value.IsHidden));
        Assert.Equal("first\nsecond", fields[1].Value.Text.ReplaceLineEndings("\n"));

        Tab.Copy(FieldKind.Other, 0);
        Services.Ui.RunUntil(() => Window.Countdown is not null);

        Assert.Equal("mock-code", Clipboard.Text);
        Assert.Equal(Messages.Get(UiText.CopiedField), View.Overlay);
    }

    [Theory]
    [InlineData(CommandId.CopyPassword, UiText.OverlayNoPassword)]
    [InlineData(CommandId.CopyUserName, UiText.OverlayNoUserName)]
    [InlineData(CommandId.CopyAddress, UiText.OverlayNoAddress)]
    public void A_field_that_is_missing_leaves_the_clipboard_and_says_so(
        CommandId command,
        UiText expected
    )
    {
        Show();
        Tab.SelectEntry(2);
        Clipboard.CopyElsewhere("of the user");

        Window.Choose(command);
        Services.Ui.RunUntil(() => View.Overlay is not null);

        Assert.Equal(Messages.Get(expected), View.Overlay);
        Assert.True(View.IsFailure);
        Assert.Equal("of the user", Clipboard.Text);
        Assert.Null(Window.Countdown);
    }

    [Fact]
    public async Task The_seconds_run_down_to_the_clearing_and_the_message_fades_after_one()
    {
        await CopyAsync();
        for (var left = 14; left > 0; left--)
        {
            await ElapseAsync(left == 14 ? 3 : 2);
            Services.Ui.RunUntil(() =>
                Window.Countdown == Messages.Format(UiText.StatusCopied, "Password copied", left)
            );
            Assert.Equal("mock-pass", Clipboard.Text);
        }
        Services.Ui.RunUntil(() => View.Overlay is null);
        Assert.False(View.IsGoneAtOnce);

        await ElapseAsync(2);
        Services.Ui.RunUntil(() => Window.Countdown is null);

        Assert.Equal("", Clipboard.Text);
        Assert.Equal(1, Clipboard.Cleared);
    }

    /// <summary>The clock that measures stands still in a sleep on Linux and macOS.</summary>
    [Fact]
    public async Task A_sleep_counts_as_time_of_the_clipboard()
    {
        await CopyAsync();
        Clock.Slept = TimeSpan.FromSeconds(14);

        await ElapseAsync(3);
        Services.Ui.RunUntil(() => Window.Countdown is null);

        Assert.Equal("", Clipboard.Text);
    }

    [Fact]
    public async Task A_second_copy_starts_the_time_again()
    {
        await CopyAsync();
        await ElapseAsync(3);
        Services.Ui.RunUntil(() => Window.Countdown!.Contains("14", StringComparison.Ordinal));

        Window.Choose(CommandId.CopyUserName);
        Services.Ui.RunUntil(() => Window.Countdown!.Contains("15", StringComparison.Ordinal));

        Assert.Equal("mock-hidden", Clipboard.Text);
    }

    [Theory]
    [InlineData("lock")]
    [InlineData("lock all")]
    [InlineData("close")]
    [InlineData("exit")]
    [InlineData("sleep")]
    public async Task The_value_is_gone_at_a_lock_a_close_and_the_exit(string how)
    {
        await CopyAsync();

        End(how);

        Assert.Equal("", Clipboard.Text);
        Assert.Null(Window.Countdown);
        Assert.Null(View.Overlay);
        Assert.True(View.IsGoneAtOnce);
    }

    [Theory]
    [InlineData("lock")]
    [InlineData("close")]
    [InlineData("exit")]
    [InlineData("time")]
    public async Task What_another_program_copied_since_stays(string how)
    {
        await CopyAsync();
        Clipboard.CopyElsewhere("of the user");

        if (how == "time")
        {
            Clock.Slept = TimeSpan.FromMinutes(1);
            await ElapseAsync(3);
            Services.Ui.RunUntil(() => Window.Countdown is null);
        }
        else
        {
            End(how);
        }

        Assert.Equal("of the user", Clipboard.Text);
    }

    /// <summary>The value is read, and the system has not taken it yet, when the lock comes.</summary>
    [Fact]
    public async Task A_lock_before_the_clipboard_answers_leaves_no_value_and_no_message()
    {
        Show();
        Clipboard.IsSlow = true;
        Window.Choose(CommandId.CopyPassword);
        Services.Ui.RunUntil(() => Clipboard.Text.Length > 0);

        Window.Choose(CommandId.Lock);
        Clipboard.Answer();

        Assert.Equal("", Clipboard.Text);
        Assert.Null(Window.Countdown);
        Assert.Null(View.Overlay);
        await ClearedAsync();
    }

    /// <summary>The worker has the value, and the thread of the window has not got it.</summary>
    [Theory]
    [InlineData(CommandId.CopyPassword)]
    [InlineData(CommandId.ShowPassword)]
    public async Task A_lock_while_a_value_is_read_takes_it_away(CommandId command)
    {
        Show();
        using var reached = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        Reader.AfterField = () =>
        {
            reached.Set();
            Assert.True(goOn.Wait(TestSettings.Bound));
        };
        Window.Choose(command);
        Assert.True(reached.Wait(TestSettings.Bound, Cancel));

        Window.Choose(CommandId.Lock);
        goOn.Set();

        await Wait.Until(() => Services.Ui.Waiting > 0);
        while (Services.Ui.TryRunNext())
        {
            // The late result.
        }
        await ClearedAsync();
        Assert.Equal("", Clipboard.Text);
        Assert.Null(Tab.Shown);
        Assert.Null(View.Overlay);
    }

    [Fact]
    public async Task A_lock_in_the_middle_of_a_copy_or_a_show()
    {
        Show();
        for (var round = 0; round < 20; round++)
        {
            Tab.SelectEntry(0);
            Services.Ui.RunUntil(() => Tab.Details is not null);
            if (round % 2 == 0)
            {
                Window.Choose(CommandId.CopyPassword);
            }
            else
            {
                Window.Choose(CommandId.ShowPassword);
            }
            for (var i = 0; i < round / 2; i++)
            {
                await Task.Yield();
                Services.Ui.TryRunNext();
            }

            Window.Choose(CommandId.Lock);
            await ClearedAsync();
            while (Services.Ui.TryRunNext())
            {
                // A late answer would copy or show.
            }

            Assert.Equal("", Clipboard.Text);
            Assert.Null(Tab.Shown);
            Assert.Null(View.Overlay);
            Unlock();
        }
    }

    [Fact]
    public void A_clipboard_that_fails_says_so_in_the_place_of_the_message()
    {
        Show();
        Clipboard.Fails = true;

        Window.Choose(CommandId.CopyPassword);
        Services.Ui.RunUntil(() => View.Overlay is not null);

        Assert.Equal(Messages.Get(UiText.OverlayNotCopied), View.Overlay);
        Assert.True(View.IsFailure);
        Assert.Null(Window.Countdown);
    }

    [Fact]
    public async Task A_clearing_that_fails_tells_the_user()
    {
        await CopyAsync();
        Clipboard.Fails = true;

        Window.Choose(CommandId.CloseTab);

        Assert.Equal(Messages.Get(UiText.NoticeNotCleared), Window.Notice);
    }

    /// <summary>The user can have left, so the program tries again by itself, and tells when it worked.</summary>
    [Fact]
    public async Task A_clearing_that_failed_is_tried_again_after_growing_times()
    {
        Clipboard.KeepsText = true;
        await CopyAsync();
        Clipboard.Fails = true;
        Window.Choose(CommandId.Lock);
        Assert.Equal("mock-pass", Clipboard.Text);

        foreach (var seconds in new[] { 2, 4, 8, 16, 32, 60, 60 })
        {
            var tries = Clipboard.Cleared;
            await TimersAsync(_look, seconds);
            _timers.Advance(TimeSpan.FromSeconds(seconds) - _second);
            await TimersAsync(_look, seconds);
            Assert.Equal(tries, Clipboard.Cleared);
            _timers.Advance(_second);
            Services.Ui.RunUntil(() => Clipboard.Cleared == tries + 1);
        }
        Assert.Equal("mock-pass", Clipboard.Text);
        Assert.Equal(Messages.Get(UiText.NoticeNotCleared), Window.Notice);

        Clipboard.Fails = false;
        await TimersAsync(_look, 60);
        _timers.Advance(ClipboardController.LongestRetryTime);
        Services.Ui.RunUntil(() => Clipboard.Text.Length == 0);

        Assert.Equal(Messages.Get(UiText.NoticeClearedLater), Window.Notice);
        await TimersAsync(_look);
        await ClearedAsync();
    }

    [Theory]
    [InlineData("lock all")]
    [InlineData("close")]
    [InlineData("exit")]
    [InlineData("sleep")]
    public async Task A_clearing_that_failed_is_tried_again_by_what_comes_next(string how)
    {
        Clipboard.KeepsText = true;
        await CopyAsync();
        Clipboard.Fails = true;
        Window.Choose(CommandId.Lock);
        Assert.Equal("mock-pass", Clipboard.Text);
        Clipboard.Fails = false;

        End(how);

        Assert.Equal("", Clipboard.Text);
    }

    /// <summary>The first value is still there, and its seconds have ended with the second copy.</summary>
    [Fact]
    public async Task A_second_copy_that_fails_takes_the_first_value_away()
    {
        Clipboard.KeepsText = true;
        await CopyAsync();
        Clipboard.Fails = true;
        Window.Choose(CommandId.CopyUserName);
        Services.Ui.RunUntil(() => View.IsFailure);
        Assert.Equal(Messages.Get(UiText.OverlayNotCopied), View.Overlay);
        Assert.Equal("mock-pass", Clipboard.Text);
        Assert.Null(Window.Countdown);
        // It was tried at once, and again later.
        Assert.Equal(1, Clipboard.Cleared);
        Clipboard.Fails = false;
        // The next try, and the message of the failure.
        await TimersAsync(_look, 2, 4);
        _timers.Advance(ClipboardController.RetryTime);
        Services.Ui.RunUntil(() => Clipboard.Text.Length == 0);
    }

    /// <summary>A clipboard that another program holds does not keep the window open.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_exit_waits_for_the_clipboard_but_not_for_long(bool answers)
    {
        await CopyAsync();
        Clipboard.IsSlow = true;

        Window.RequestClose();
        Assert.False(Window.IsClosed);
        // A second click on the cross changes nothing.
        Window.RequestClose();
        Assert.False(Window.IsClosed);
        if (answers)
        {
            Clipboard.Answer();
        }
        else
        {
            // The timers of the copy go while the one of the exit comes.
            await Wait.Until(() =>
            {
                _timers.Advance(MainController.ClipboardPatience);
                Services.Ui.TryRunNext();
                return Window.IsClosed;
            });
        }

        Assert.True(Window.IsClosed);
        Assert.Equal("", Clipboard.Text);
    }

    /// <summary>The program that holds the clipboard is often gone after a moment.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_exit_tries_again_until_its_time_is_over(bool letsGo)
    {
        Clipboard.KeepsText = true;
        await CopyAsync();
        Clipboard.Fails = true;
        Window.Choose(CommandId.Lock);
        Assert.Equal("mock-pass", Clipboard.Text);

        Assert.Equal(Workers.CloseBound, Controller.CloseTimeLeft);
        Window.RequestClose();
        var passed = TimeSpan.Zero;
        await PassAsync(() => Clipboard.Cleared >= 5);
        Assert.False(Window.IsClosed);
        Clipboard.Fails = !letsGo;
        await PassAsync(() => Window.IsClosed);

        Assert.Equal(letsGo ? "" : "mock-pass", Clipboard.Text);
        Assert.Equal(letsGo, passed < MainController.ClipboardPatience);
        // The databases are cleared beside it, so both count against the same time.
        Assert.Equal(Workers.CloseBound - passed, Controller.CloseTimeLeft);

        Task PassAsync(Func<bool> isDone) =>
            Wait.Until(() =>
            {
                // A worker sets the timer of the next try. Until then the next one is that of the exit.
                if (
                    !isDone()
                    && _timers.Waiting > 0
                    && _timers.UntilNext is var next
                    && next <= ClipboardController.ExitRetryTime
                )
                {
                    _timers.Advance(next);
                    passed += next;
                }
                while (Services.Ui.TryRunNext()) { }
                return isDone();
            });
    }

    [Fact]
    public async Task Without_a_time_the_value_stays_until_the_lock()
    {
        Show();
        Window.Choice = new PrivacySettings(ClearSeconds: 0);
        Window.Choose(CommandId.Preferences);
        Window.Choose(CommandId.CopyPassword);
        Services.Ui.RunUntil(() => Window.Countdown is not null);
        Assert.Equal(
            Messages.Format(UiText.StatusCopiedUntilLock, "Password copied"),
            Window.Countdown
        );

        await ElapseAsync(2);
        Services.Ui.RunUntil(() => View.Overlay is null);
        Assert.Equal("mock-pass", Clipboard.Text);
        Window.Choose(CommandId.Lock);

        Assert.Equal("", Clipboard.Text);
    }

    [Fact]
    public async Task A_value_shows_until_the_button_or_for_thirty_seconds()
    {
        Show();
        ShowPassword();
        var value = Tab.Shown!;
        Assert.Equal("mock-pass", value.Span.ToString());

        Tab.Show(FieldKind.Password);
        Assert.Null(Tab.Shown);
        Assert.Throws<ObjectDisposedException>(() => value.Span.Length);
        await TimersAsync(_look);

        ShowPassword();
        await TimersAsync(_look, 30);
        _timers.Advance(FieldController.ShowTime - _second);
        Services.Ui.TryRunNext();
        Assert.NotNull(Tab.Shown);
        await TimersAsync(_look, 30);
        _timers.Advance(_second);
        Services.Ui.RunUntil(() => Tab.Shown is null);
    }

    [Theory]
    [InlineData("entry")]
    [InlineData("field")]
    [InlineData("tab")]
    [InlineData("lock")]
    [InlineData("search")]
    [InlineData("minimize")]
    public void Another_entry_field_or_tab_hides_it(string how)
    {
        Show();
        var tab = Tab;
        ShowPassword();
        var value = tab.Shown!;

        switch (how)
        {
            case "entry":
                tab.SelectEntry(1);
                break;
            case "field":
                tab.Show(FieldKind.Other, 0);
                Services.Ui.RunUntil(() => tab.Shown is not null);
                Assert.Equal("mock-code", tab.Shown!.Span.ToString());
                break;
            case "tab":
                Choose(Write("other.kdbx"));
                break;
            case "search":
                tab.Search("other");
                Services.Ui.RunUntil(() => tab.Shown is null);
                break;
            case "minimize":
                View.Minimize();
                break;
            default:
                Window.Choose(CommandId.LockAll);
                break;
        }

        Assert.Throws<ObjectDisposedException>(() => value.Span.Length);
        Assert.NotEqual(value, tab.Shown);
    }

    /// <summary>It would show in a window that is minimized by then.</summary>
    [Fact]
    public async Task A_value_that_is_being_read_does_not_show_after_the_minimizing()
    {
        Show();
        Window.Choose(CommandId.ShowPassword);

        View.Minimize();
        // The timer of the lock alone, and nothing that waits for the thread.
        await TimersAsync(_look);
        while (Services.Ui.TryRunNext()) { }
        Assert.Null(Tab.Shown);

        // What comes next shows, and only that.
        ShowPassword();
        Assert.Equal("mock-pass", Tab.Shown!.Span.ToString());
    }

    [Fact]
    public void A_value_that_is_too_long_is_copied_but_not_shown()
    {
        Open(
            Write(
                "mock.kdbx",
                Entry(
                    "One",
                    more: Field("Password", new string('x', FieldController.LongestShown + 1))
                        + Field("Large", new string('y', FieldController.LongestCopied + 1))
                )
            )
        );
        Tab.SelectEntry(0);
        Services.Ui.RunUntil(() => Tab.Details is not null);

        Window.Choose(CommandId.ShowPassword);
        Services.Ui.RunUntil(() => View.Overlay is not null);
        Assert.Equal(Messages.Get(UiText.OverlayTooLongToShow), View.Overlay);
        Assert.Null(Tab.Shown);
        Window.Choose(CommandId.CopyPassword);
        Services.Ui.RunUntil(() => Clipboard.Text.Length > 0);
        Tab.Copy(FieldKind.Other, 0);
        Services.Ui.RunUntil(() => View.Overlay == Messages.Get(UiText.OverlayTooLongToCopy));
        Assert.StartsWith("x", Clipboard.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_commands_need_a_selected_entry()
    {
        CommandId[] commands =
        [
            CommandId.CopyPassword,
            CommandId.CopyUserName,
            CommandId.CopyAddress,
            CommandId.ShowPassword,
        ];
        Check(false);
        Show();
        Check(true);
        Window.Choose(CommandId.Lock);
        Check(false);

        void Check(bool expected) =>
            Assert.All(commands, command => Assert.Equal(expected, View.Enabled[command]));
    }

    private async Task CopyAsync()
    {
        Show();
        Window.Choose(CommandId.CopyPassword);
        Services.Ui.RunUntil(() => Window.Countdown is not null);
        // The countdown and the message.
        await TimersAsync(_look, 1, 1);
    }

    /// <summary>Waits until exactly these timers wait.</summary>
    /// <param name="seconds">What they were set to, in order.</param>
    private Task TimersAsync(params int[] seconds) =>
        Wait.Until(() => _timers.Seconds.SequenceEqual(seconds));

    private void ShowPassword()
    {
        Window.Choose(CommandId.ShowPassword);
        Services.Ui.RunUntil(() => Tab.Shown is not null);
    }

    /// <summary>Waits until all timers are set, and lets a second pass.</summary>
    /// <param name="timers">Their number, with the one of the automatic lock.</param>
    private async Task ElapseAsync(int timers)
    {
        if (timers > 0)
        {
            await Wait.Until(() => _timers.Waiting == timers);
            _timers.Advance(_second);
        }
    }

    private void End(string how)
    {
        switch (how)
        {
            case "lock":
                Window.Choose(CommandId.Lock);
                break;
            case "lock all":
                Window.Choose(CommandId.LockAll);
                break;
            case "close":
                Window.Choose(CommandId.CloseTab);
                break;
            case "sleep":
                Watch.Tell(Core.Util.Os.DesktopChange.Sleeps);
                break;
            default:
                Window.RequestClose();
                Assert.True(Window.IsClosed);
                break;
        }
    }

    /// <summary>Three entries; the first one is selected and its details show.</summary>
    private void Show()
    {
        Open(
            Write(
                "mock.kdbx",
                $"<Entry>{Id()}{Field("Title", "1")}"
                    + Field("URL", "https://me:mock@example.invalid/a?b")
                    + Field("UserName", "{p:mock-hidden}", isProtected: true)
                    + Field("Password", "{p:mock-pass}", isProtected: true)
                    + Field("Code", "{p:mock-code}", isProtected: true)
                    + Field("Plain", "first\nsecond")
                    + "</Entry>"
                    + Entry(
                        "2",
                        "other-user",
                        "ftp://other.invalid",
                        "<Times><LastModificationTime>2026-12-01T20:00:00Z</LastModificationTime></Times>"
                            + Field("Password", "{p:other-pass}", isProtected: true)
                    )
                    + Entry("3")
            )
        );
        Tab.SelectEntry(0);
        Services.Ui.RunUntil(() => Tab.Details is not null);
    }
}
