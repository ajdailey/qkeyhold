using QKeyhold.App.Command;
using QKeyhold.App.Config;
using QKeyhold.App.Controller;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Storage;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.App.Tests.Databases;

/// <summary>The form that opens a database.</summary>
public sealed class UnlockTests : DatabaseTest
{
    [Fact]
    public void A_chosen_file_shows_its_form_and_is_not_read_yet()
    {
        Choose(PathOf("missing.kdbx"));

        Assert.Equal(FileChoice.Database, View.Asked);
        Assert.Equal(new TabHeader("missing", PathOf(""), TabState.Locked, false), Tab.Header);
        Assert.Equal(
            new UnlockForm("Unlock missing.kdbx", PathOf(""), null, null, IsWorking: false),
            Tab.Form
        );
        Assert.Equal("missing.kdbx - QKeyhold", Window.Title);
    }

    [Fact]
    public void The_right_password_opens_the_database_and_nothing_stays_in_the_form()
    {
        Choose(Write("mock.kdbx", Entry("One")));

        StartUnlock();

        Assert.True(Tab.Form!.IsWorking);
        Assert.Equal(TabState.Unlocking, Tab.Header!.State);
        Assert.False(Tab.HasTyped);
        RunUntil(TabState.Open);
        Assert.Equal(["One"], Tab.Titles);
        Assert.Null(Tab.ReadOnly);
        Assert.Equal([true, false], Window.Busy);
    }

    [Fact]
    public void A_wrong_password_keeps_the_key_file_and_empties_the_field()
    {
        var keyFile = Write("mock.key", new byte[32]);
        Choose(Write("mock.kdbx", Entry("One")));
        ChooseKeyFile(keyFile);

        StartUnlock("mock-wrong");
        RunUntil(TabState.Locked);

        Assert.Equal("mock.key", Tab.Form!.KeyFile);
        Assert.Equal(Messages.Get(UiText.OpenWrongKey), Tab.Form.Failure);
        Assert.False(Tab.HasTyped);
        Tab.RemoveKeyFile();
        Assert.Null(Tab.Form.KeyFile);
        StartUnlock("mock-wrong");
        RunUntil(TabState.Locked);
        Assert.Equal(Messages.Get(UiText.OpenWrongPassword), Tab.Form.Failure);
    }

    [Theory]
    [InlineData("password", Fixture.Password, null)]
    [InlineData("keyfile", "", Fixture.KeyFile)]
    [InlineData("both", Fixture.Password, Fixture.KeyFile)]
    public void Password_key_file_or_both_open_a_file_of_KeePass(
        string kind,
        string password,
        string? keyFile
    )
    {
        Choose(Path.Combine(_data, $"keepass-40-aes-argon2id-{kind}.kdbx"));
        if (keyFile is not null)
        {
            ChooseKeyFile(Path.Combine(_data, keyFile));
        }

        StartUnlock(password);
        RunUntil(TabState.Open);

        Assert.Equal("Everything", Assert.Single(Tab.Titles, title => title == "Everything"));
    }

    /// <summary>The next unlock in the tab needs it again. Nothing else learns of it.</summary>
    [Fact]
    public async Task The_key_file_stays_with_its_tab_until_that_closes()
    {
        var path = Path.Combine(_data, "keepass-40-aes-argon2id-both.kdbx");
        Choose(path);
        ChooseKeyFile(Path.Combine(_data, Fixture.KeyFile));
        for (var round = 0; round < 2; round++)
        {
            Unlock();
            Window.Choose(round == 0 ? CommandId.Lock : CommandId.LockAll);
            Assert.Equal(Fixture.KeyFile, Tab.Form!.KeyFile);
        }
        await Wait.Until(() => Services.App.Settings.Current.Recent.Count > 0);

        Window.Choose(CommandId.CloseTab);
        Choose(path);

        Assert.Null(Tab.Form!.KeyFile);
        Assert.Empty(await Services.App.Workers.CloseAsync(TestSettings.Bound));
        Assert.DoesNotContain(
            Fixture.KeyFile,
            File.ReadAllText(Path.Combine(Services.Settings, SettingsStore.FileName)),
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            Fixture.KeyFile,
            string.Join('\n', Services.App.Recent.Snapshot()),
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(View.Recent, file => file.Name == Fixture.KeyFile);
    }

    /// <summary>The user sees one unlock: one progress, and one message that names no second try.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_key_file_and_nothing_typed_is_one_unlock_also_with_an_empty_password(bool fits)
    {
        var key = MockFile.Repeat(7, 32);
        var file = new MockFile
        {
            Password = "",
            KeyFile = fits ? key : MockFile.Repeat(8, 32),
            Document = MockFile.Wrap(Entry("One")),
        }.WithFields4();
        var tries = 0;
        Reader.BeforeOpen = _ => Interlocked.Increment(ref tries);
        Choose(Write("mock.kdbx", file));
        ChooseKeyFile(Write("mock.key", key));
        Tab.Calls.Clear();

        StartUnlock("");
        RunUntil(fits ? TabState.Open : TabState.Locked);

        Assert.Equal(2, tries);
        Assert.Equal([true, false], Window.Busy);
        Assert.Equal(fits ? 1 : 2, Tab.Calls.Count(call => call == nameof(Tab.ShowUnlock)));
        Assert.Equal(fits ? null : Messages.Get(UiText.OpenWrongKeyFile), Tab.Form!.Failure);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task One_Cancel_ends_both_tries(int canceled)
    {
        var tries = 0;
        using var reached = new ManualResetEventSlim();
        Reader.BeforeOpen = cancel =>
        {
            if (Interlocked.Increment(ref tries) == canceled)
            {
                reached.Set();
                cancel.WaitHandle.WaitOne(TestSettings.Bound);
            }
        };
        Choose(Write("mock.kdbx", Entry("One")));
        ChooseKeyFile(Write("mock.key", new byte[32]));
        StartUnlock("");
        Assert.True(reached.Wait(TestSettings.Bound, Cancel));

        Tab.Cancel();

        Services.Ui.RunUntil(() => !Window.Busy[^1]);
        Assert.Empty(await Services.App.Workers.CloseAsync(TestSettings.Bound));
        Assert.Equal(canceled, tries);
        Assert.Equal((false, (string?)null), (Tab.Form!.IsWorking, Tab.Form.Failure));
    }

    [Fact]
    public void A_key_file_alone_that_does_not_fit_asks_for_the_password()
    {
        Choose(Write("mock.kdbx", Entry("One")));
        ChooseKeyFile(Write("mock.key", new byte[32]));

        StartUnlock("");
        RunUntil(TabState.Locked);

        Assert.Equal(Messages.Get(UiText.OpenWrongKeyFile), Tab.Form!.Failure);
    }

    [Fact]
    public void A_key_file_that_is_gone_is_told()
    {
        Choose(Write("mock.kdbx", Entry("One")));
        ChooseKeyFile(PathOf("gone.key"));

        StartUnlock();
        RunUntil(TabState.Locked);

        Assert.Equal(Messages.Format(UiText.OpenNoKeyFile, "64 MB"), Tab.Form!.Failure);
        Assert.Empty(Reader.Opened);
    }

    [Theory]
    [InlineData("")]
    [InlineData("mock.key")]
    [InlineData("\0")]
    public void A_path_no_key_file_can_have_is_told_and_the_password_cleared(string path)
    {
        Choose(Write("mock.kdbx", Entry("One")));
        ChooseKeyFile(path);

        StartUnlock();

        Assert.Equal(TabState.Locked, Tab.Header!.State);
        Assert.Equal(Messages.Format(UiText.OpenNoKeyFile, "64 MB"), Tab.Form!.Failure);
    }

    [Fact]
    public void Cancel_gives_the_form_back_at_once()
    {
        using var reached = new ManualResetEventSlim();
        Reader.BeforeOpen = cancel =>
        {
            reached.Set();
            cancel.WaitHandle.WaitOne(TestSettings.Bound);
            cancel.ThrowIfCancellationRequested();
        };
        Choose(Write("mock.kdbx", Entry("One")));
        StartUnlock();
        Assert.True(reached.Wait(TestSettings.Bound, Cancel));

        Tab.Cancel();

        Assert.Equal((false, (string?)null), (Tab.Form!.IsWorking, Tab.Form.Failure));
        Reader.BeforeOpen = null;
        Unlock();
        Assert.Equal(["One"], Tab.Titles);
    }

    [Fact]
    public void A_second_Enter_starts_no_second_try()
    {
        Choose(Write("mock.kdbx", Entry("One")));

        StartUnlock();
        StartUnlock();
        RunUntil(TabState.Open);

        Assert.Single(Reader.Opened);
        Assert.True(Tab.HasTyped);
        Window.Choose(CommandId.Lock);
        Assert.False(Tab.HasTyped);
    }

    [Fact]
    public void A_file_that_is_missing_is_told()
    {
        Choose(PathOf("missing.kdbx"));

        StartUnlock();
        RunUntil(TabState.Locked);

        Assert.Equal(Messages.Get(UiText.LoadMissing), Tab.Form!.Failure);
        Assert.Empty(View.Recent);
    }

    [Fact]
    public void An_unexpected_failure_is_told_and_logged_without_its_message()
    {
        Reader.BeforeOpen = _ => throw new NotSupportedException("mock private path");
        Choose(Write("mock.kdbx", Entry("One")));

        StartUnlock();
        RunUntil(TabState.Locked);

        Assert.Equal(Messages.Get(UiText.OpenFailed), Tab.Form!.Failure);
        var log = string.Join('\n', Services.App.Recent.Snapshot());
        Assert.Contains(
            "unlock-database failed: NotSupportedException",
            log,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("private", log, StringComparison.Ordinal);
    }

    [Fact]
    public void A_failure_after_the_opening_clears_the_database()
    {
        Reader.BeforeList = () => throw new NotSupportedException();
        Choose(Write("mock.kdbx", Entry("One")));

        StartUnlock();
        RunUntil(TabState.Locked);

        Assert.True(Assert.Single(Reader.Opened).Pool.IsCleared);
    }

    [Fact]
    public void A_high_cost_is_asked_about_and_the_password_entered_again()
    {
        var file = MockFile.Version4(MockFile.Wrap(Entry("One")));
        // Too many lanes, the cheapest cost over the limits. No file has this key: the try goes on to it.
        file.With(11, MockFile.Argon2(1, 65 * 8192, 65));
        Choose(Write("mock.kdbx", file));

        StartUnlock();
        RunUntil(TabState.Locked);

        Assert.True(Tab.Question!.DeclineIsDefault);
        Assert.Contains("520 KB", Tab.Question.Text, StringComparison.Ordinal);
        Assert.Null(Tab.Form!.Failure);
        Tab.Answer(false);
        StartUnlock();
        RunUntil(TabState.Locked);
        Tab.Answer(true);
        Assert.Equal(Messages.Get(UiText.CostAccepted), Tab.Form.Failure);
        StartUnlock();
        RunUntil(TabState.Locked);
        Assert.Null(Tab.Question);
        Assert.Equal(Messages.Get(UiText.OpenWrongPassword), Tab.Form.Failure);
        // The user accepted what the file asked for, not what another one in its place does.
        Write("mock.kdbx", file.With(11, MockFile.Argon2(1, 66 * 8192, 66)));
        StartUnlock();
        RunUntil(TabState.Locked);
        Assert.NotNull(Tab.Question);
    }

    [Fact]
    public void An_accepted_cost_is_forgotten_at_a_lock()
    {
        var file = MockFile.Version4().With(11, MockFile.Argon2(1, 65 * 8192, 65));
        Choose(Write("mock.kdbx", file));
        StartUnlock();
        RunUntil(TabState.Locked);
        Tab.Answer(true);
        StartUnlock();

        Window.Choose(CommandId.Lock);

        Assert.Null(Tab.Form!.Failure);
        StartUnlock();
        RunUntil(TabState.Locked);
        Assert.NotNull(Tab.Question);
    }

    [Fact]
    public void Why_a_database_is_read_only_is_told_once_for_each_reason()
    {
        var file = new MockFile
        {
            Minor = 9,
            Document = MockFile.Wrap(Entry("One") + "<IconID>x</IconID>"),
        }.WithFields4();

        Open(Write("mock.kdbx", file));

        var lines = Tab.ReadOnly!.Split(Environment.NewLine);
        Assert.Contains(Messages.Get(UiText.ReadOnlyNewer), lines);
        Assert.Contains(Messages.Get(UiText.ReadOnlyFlawed), lines);
        Assert.Equal(lines.Distinct(), lines);
    }

    /// <summary>A new kind of error must get a text of its own, not the general one.</summary>
    [Fact]
    public void Every_error_has_a_text_that_says_what_to_do()
    {
        var general = Messages.Get(UiText.OpenFailed);
        SessionResult[] results =
        [
            .. Enum.GetValues<LoadError>().Select(error => new SessionResult.NotLoaded(error)),
            .. Enum.GetValues<DatabaseError>()
                .Select(error => new SessionResult.NotOpened(new OpenResult.Refused(error))),
            new SessionResult.NoKeyFile(),
        ];

        Assert.All(results, result =>
            Assert.NotEqual(general, UnlockTexts.Failure(result, true, true))
        );
        Assert.All(Enum.GetValues<ReadOnlyReason>(), reason =>
            Assert.NotNull(UnlockTexts.ReadOnly([reason]))
        );
        Assert.Null(UnlockTexts.ReadOnly([]));
    }

    private static readonly string _data = Path.Combine(AppContext.BaseDirectory, "data");

    private void ChooseKeyFile(string path)
    {
        View.Choice = path;
        Tab.RequestKeyFile();
        Assert.Equal(FileChoice.KeyFile, View.Asked);
    }
}
