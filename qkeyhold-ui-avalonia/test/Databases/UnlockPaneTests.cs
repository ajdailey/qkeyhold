using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using QKeyhold.App.Command;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Kdbx.Tests.Support;
using QKeyhold.Ui.Secrets;

namespace QKeyhold.Ui.Tests.Databases;

/// <summary>The form that unlocks a database, with the keys and the mouse of a user.</summary>
public sealed class UnlockPaneTests : IDisposable
{
    private readonly DatabaseFixture _fixture = new();
    private int _requests;

    private SecretField Box => _fixture.Tab.Form.Password.Box;

    private bool IsEmpty
    {
        get
        {
            using var text = Box.Take();
            return text.Span.IsEmpty;
        }
    }

    public void Dispose() => _fixture.Dispose();

    [AvaloniaFact]
    public async Task A_file_opens_with_the_keyboard_alone()
    {
        await Choose();
        Assert.Same(Box, _fixture.Focused);
        Assert.True(_fixture.View.Start.IsVisible);
        Assert.False(Shown<Border>(_fixture.View, "TabBar"));

        await _fixture.Unlock();

        Assert.Equal(1, _requests);
        Assert.Same(_fixture.Entries, _fixture.Focused);
        Assert.False(_fixture.View.Start.IsVisible);
        Assert.True(Shown<Border>(_fixture.View, "TabBar"));
        Assert.Equal(12, _fixture.Spoken(_fixture.Entries).Length);
        Assert.True(IsEmpty);
    }

    /// <summary>A key that is held sends the form once, and does not press Cancel, which has the focus then.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_held_Enter_sends_the_form_once(bool isOnButton)
    {
        await Choose();
        _fixture.Type("wrong");
        if (isOnButton)
        {
            Find<Button>("UnlockButton").Focus();
        }
        using var goOn = new ManualResetEventSlim();
        _fixture.Main.Engine.BeforeOpen = cancel => goOn.Wait(TestSettings.Bound, cancel);

        Hold();
        Assert.Equal(TabState.Unlocking, _fixture.Tab.Header.State);
        Assert.Same(Find<Button>("CancelButton"), _fixture.Focused);
        Hold();
        Assert.Equal(TabState.Unlocking, _fixture.Tab.Header.State);
        goOn.Set();
        await _fixture.Until(TabState.Locked);
        Hold();

        Assert.Equal(1, _requests);
        Assert.Equal(Messages.Get(UiText.OpenWrongPassword), Find<TextBlock>("FailureText").Text);
        _fixture.Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        _fixture.Press(PhysicalKey.Enter);
        Assert.Equal(2, _requests);
        await _fixture.Until(TabState.Locked);

        void Hold()
        {
            _fixture.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            _fixture.Layout();
        }
    }

    /// <summary>A lock can show the form, or a question come, while the key is down.</summary>
    [AvaloniaTheory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.Escape)]
    [InlineData(PhysicalKey.Space)]
    public async Task A_key_held_since_before_a_question_does_not_answer(PhysicalKey key)
    {
        await Choose();
        var answers = 0;
        Down();
        _fixture.Tab.Ask(new QuestionForm("mock", UiText.ButtonGoOn, UiText.ButtonCancel), _ =>
            answers++
        );
        _fixture.Layout();
        _fixture.Tab.Question!.First.Focus();

        Down();
        Up();
        Assert.Equal(0, answers);
        Down();
        Up();

        Assert.Equal(1, answers);

        void Down() => _fixture.Window.KeyPressQwerty(key, RawInputModifiers.None);

        void Up() => _fixture.Window.KeyReleaseQwerty(key, RawInputModifiers.None);
    }

    /// <summary>A dialog closes with the press, and the window behind it gets the repeats.</summary>
    [AvaloniaFact]
    public async Task An_Enter_held_since_a_dialog_does_not_send_the_form()
    {
        await Choose();
        _fixture.Type("wrong");
        _fixture.Run(CommandId.Preferences);
        await Wait.Until(() => _fixture.Window.OwnedWindows is [{ IsActive: true }]);
        var dialog = _fixture.Window.OwnedWindows[0];
        dialog.FindControl<Button>("OkButton")!.Focus();
        dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await Wait.Until(() => _fixture.Window is { OwnedWindows.Count: 0, IsActive: true });
        Box.Focus();

        _fixture.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal(0, _requests);
        _fixture.Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        _fixture.Press(PhysicalKey.Enter);

        Assert.Equal(1, _requests);
        await _fixture.Until(TabState.Locked);
    }

    /// <summary>macOS tells no release of a key while Cmd is down, so that of Cmd ends the press.</summary>
    [AvaloniaFact]
    public async Task A_release_behind_Cmd_leaves_the_next_press()
    {
        await Choose();
        _fixture.Window.KeyPressQwerty(PhysicalKey.MetaLeft, RawInputModifiers.None);
        _fixture.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Meta);
        _fixture.Window.KeyReleaseQwerty(PhysicalKey.MetaLeft, RawInputModifiers.None);
        Assert.Equal(0, _requests);

        _fixture.Press(PhysicalKey.Enter);

        Assert.Equal(1, _requests);
        await _fixture.Until(TabState.Locked);
    }

    [AvaloniaFact]
    public async Task A_wrong_password_empties_the_field_and_says_what_to_do()
    {
        await Choose();
        _fixture.Type("wrong");
        _fixture.Click(Find<Button>("UnlockButton"));
        await _fixture.Until(TabState.Locked);

        Assert.True(IsEmpty);
        Assert.Same(Box, _fixture.Focused);
        Assert.True(Shown<Border>(_fixture.Tab.Form, "FailureBox"));

        await _fixture.Unlock();
        Assert.Equal(TabState.Open, _fixture.Tab.Header.State);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cancel_and_Escape_end_the_opening(bool byKey)
    {
        await Choose();
        using var hasStarted = new ManualResetEventSlim();
        _fixture.Main.Engine.BeforeOpen = cancel =>
        {
            hasStarted.Set();
            cancel.WaitHandle.WaitOne(TestSettings.Bound);
        };
        _fixture.Type(Fixture.Password);
        _fixture.Press(PhysicalKey.Enter);
        await Wait.Until(() => hasStarted.IsSet);
        Assert.False(Box.IsEnabled);
        Assert.True(Find<ProgressBar>("Progress").IsEffectivelyVisible);

        if (byKey)
        {
            _fixture.Press(PhysicalKey.Escape);
        }
        else
        {
            _fixture.Click(Find<Button>("CancelButton"));
        }

        Assert.Equal(TabState.Locked, _fixture.Tab.Header.State);
        Assert.Same(Box, _fixture.Focused);
        Assert.False(Find<ProgressBar>("Progress").IsIndeterminate);
        _fixture.Main.Engine.BeforeOpen = null;
        await _fixture.Unlock();
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Enter_waits_for_a_paste(bool brings)
    {
        await Choose();
        var clipboard = new TaskCompletionSource<string?>();
        var paste = Box.PasteAsync(() => clipboard.Task);

        _fixture.Press(PhysicalKey.Enter);
        Assert.Equal(0, _requests);
        clipboard.SetResult(brings ? Fixture.Password : null);
        await paste;

        Assert.Equal(brings ? 1 : 0, _requests);
        if (brings)
        {
            await _fixture.Until(TabState.Open);
        }
    }

    [AvaloniaFact]
    public async Task A_password_lost_by_a_change_of_the_tab_is_told()
    {
        await _fixture.Open(MockContent.Personal(), "one.kdbx");
        await _fixture.Choose(_fixture.Write("two.kdbx", MockContent.Personal()));
        var two = _fixture.Tab;
        _fixture.Type("half");

        _fixture.Press(PhysicalKey.PageUp, RawInputModifiers.Control);
        Assert.NotSame(two, _fixture.Tab);
        _fixture.Press(PhysicalKey.PageDown, RawInputModifiers.Control);

        Assert.Same(two, _fixture.Tab);
        Assert.Same(Box, _fixture.Focused);
        Assert.Contains(Messages.Get(UiText.UnlockPasswordLost), _fixture.AllText());
        Assert.DoesNotContain(Messages.Get(UiText.SecretLost), _fixture.AllText());
        _fixture.Type("x");
        Assert.DoesNotContain(Messages.Get(UiText.UnlockPasswordLost), _fixture.AllText());
        Assert.False(IsEmpty);
    }

    /// <summary>Nothing was typed, so nothing is told.</summary>
    [AvaloniaFact]
    public async Task An_empty_field_is_not_lost()
    {
        await _fixture.Open(MockContent.Personal(), "one.kdbx");
        await _fixture.Choose(_fixture.Write("two.kdbx", MockContent.Personal()));

        _fixture.Press(PhysicalKey.PageUp, RawInputModifiers.Control);
        _fixture.Press(PhysicalKey.PageDown, RawInputModifiers.Control);

        Assert.DoesNotContain(Messages.Get(UiText.UnlockPasswordLost), _fixture.AllText());
    }

    [AvaloniaFact]
    public async Task Lock_All_empties_the_field_of_each_tab()
    {
        await _fixture.Open(MockContent.Personal(), "one.kdbx");
        await _fixture.Choose(_fixture.Write("two.kdbx", MockContent.Personal()));
        _fixture.Type("half");

        _fixture.Press(PhysicalKey.L, RawInputModifiers.Control | RawInputModifiers.Shift);

        Assert.True(IsEmpty);
        Assert.All(_fixture.View.Heads, head =>
            Assert.Equal(TabState.Locked, head.Tab.Header.State)
        );
    }

    [AvaloniaFact]
    public async Task A_key_file_is_chosen_and_removed()
    {
        await Choose();
        _fixture.Storage.Answer = new Uri(_fixture.Write("mock.keyx", [1, 2, 3]));

        _fixture.Window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        _fixture.Window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.Alt);
        _fixture.Window.KeyReleaseQwerty(PhysicalKey.C, RawInputModifiers.Alt);
        _fixture.Window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        await Wait.Until(() => Find<TextBlock>("KeyFileText").Text == "mock.keyx");

        Assert.Equal(Messages.Get(UiText.ChooseKeyFileTitle), _fixture.Storage.Asked[^1].Title);
        _fixture.Type("wrong");
        _fixture.Press(PhysicalKey.Enter);
        await _fixture.Until(TabState.Locked);
        Assert.Equal(Messages.Get(UiText.OpenWrongKey), Find<TextBlock>("FailureText").Text);
        Assert.Equal("mock.keyx", Find<TextBlock>("KeyFileText").Text);

        _fixture.Click(Find<Button>("RemoveButton"));
        Assert.Equal(Messages.Get(UiText.UnlockNoKeyFile), Find<TextBlock>("KeyFileText").Text);
        Assert.False(Find<Button>("RemoveButton").IsVisible);
        Assert.Same(Box, _fixture.Focused);
    }

    /// <summary>Enter declines, because a quick answer is a risk.</summary>
    [AvaloniaFact]
    public async Task A_high_cost_is_asked_and_a_lock_takes_the_question_away()
    {
        var file = MockFile.Version4(MockFile.Wrap(""));
        // Too many lanes: the cheapest cost over the limits.
        file.With(11, MockFile.Argon2(1, 65 * 8192, 65));
        await _fixture.Choose(_fixture.Write("mock.kdbx", file.Build()));
        await Ask();
        Assert.False(Box.IsEffectivelyEnabled);
        _fixture.Press(PhysicalKey.Enter);
        Assert.Null(_fixture.Tab.Question);
        Assert.Same(Box, _fixture.Focused);

        await Ask();
        _fixture.Click(_fixture.Tab.Question!.FindControl<Button>("AcceptButton")!);
        Assert.Equal(Messages.Get(UiText.CostAccepted), Find<TextBlock>("FailureText").Text);
        Assert.Same(Box, _fixture.Focused);

        _fixture.Tab.Ask(new QuestionForm("mock", UiText.ButtonGoOn, UiText.ButtonCancel), _ =>
            Assert.Fail("A question that was taken away has no answer")
        );
        _fixture.Tab.CloseQuestion();
        Assert.Null(_fixture.Tab.Question);
        Assert.True(Box.IsEffectivelyEnabled);

        async Task Ask()
        {
            _fixture.Type(Fixture.Password);
            _fixture.Press(PhysicalKey.Enter);
            await Wait.Until(() => _fixture.Tab.Question is not null);
            _fixture.Layout();
        }
    }

    [AvaloniaFact]
    public async Task The_access_keys_of_form_menus_and_recent_files_are_free_of_conflict()
    {
        await Choose();
        _fixture.Window.ShowWarningMarker(true);
        Find<Button>("RemoveButton").IsVisible = true;
        _fixture.Layout();

        AccessKeys.CheckControls(_fixture.View);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_window_that_shows_no_files_says_so(bool isElsewhere)
    {
        _fixture.Storage.Throws = !isElsewhere;
        _fixture.Storage.Answer = new Uri("https://files.example.com/mock.kdbx");

        _fixture.Press(PhysicalKey.O, RawInputModifiers.Control);
        var notice = _fixture.Window.FindControl<TextBlock>("NoticeText")!;
        await Wait.Until(() => notice.Text is not null);

        Assert.Equal(
            Messages.Get(isElsewhere ? UiText.NoticeNotAPlace : UiText.NoticeNoFileChooser),
            notice.Text
        );
        // The next try is not blocked, and Cancel does nothing.
        (_fixture.Storage.Throws, _fixture.Storage.Answer) = (false, null);
        _fixture.Press(PhysicalKey.O, RawInputModifiers.Control);
        Assert.Equal(2, _fixture.Storage.Asked.Count);
        Assert.Null(_fixture.View.Selected);
    }

    [AvaloniaFact]
    public async Task A_recent_file_opens_from_the_list_and_replaces_the_one_before()
    {
        await _fixture.Open(MockContent.Personal(), "one.kdbx");
        _fixture.Run(CommandId.CloseTab);
        await _fixture.Open(MockContent.Personal(), "two.kdbx");
        _fixture.Run(CommandId.CloseTab);
        _fixture.Layout();
        Assert.Contains(Messages.Get(UiText.MainChoose), _fixture.AllText());
        Assert.Equal(2, _fixture.View.Start.Files.Count());

        _fixture.Click(_fixture.View.Start.Files.First());
        Assert.Equal("two", _fixture.Tab.Header.Name);
        Assert.Same(Box, _fixture.Focused);
        _fixture.Click(_fixture.View.Start.Files.Last());

        Assert.Equal("one", _fixture.Tab.Header.Name);
        Assert.Single(_fixture.View.Heads);

        // Enter that is held on a file does not send the form that it opens.
        _fixture.View.Start.Files.First().Focus();
        _fixture.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Same(Box, _fixture.Focused);
        _fixture.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal(TabState.Locked, _fixture.Tab.Header.State);
        _fixture.Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await _fixture.Unlock();
    }

    private async Task Choose()
    {
        await _fixture.Choose(_fixture.Write("mock.kdbx", MockContent.Personal()));
        _fixture.Tab.UnlockRequested += () => _requests++;
    }

    private T Find<T>(string name)
        where T : Control => _fixture.Tab.Form.FindControl<T>(name)!;

    private static bool Shown<T>(Control owner, string name)
        where T : Control => owner.FindControl<T>(name)!.IsEffectivelyVisible;
}
