using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using QKeyhold.App.Command;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Core.Util.Os;
using QKeyhold.Ui.Databases;
using QKeyhold.Ui.Secrets;

namespace QKeyhold.Ui.Tests.Databases;

/// <summary>Copies and shown values in the real window, with its keys and a clipboard of the test.</summary>
public sealed class FieldViewTests : IDisposable
{
    private const RawInputModifiers _ctrl = RawInputModifiers.Control;
    private const RawInputModifiers _ctrlShift = _ctrl | RawInputModifiers.Shift;

    private DatabaseFixture _fixture = new();

    private TextBlock Countdown => _fixture.Window.FindControl<TextBlock>("CountdownText")!;

    private DetailsParts Parts => _fixture.Tab.Panes.Details.Parts!;

    public void Dispose() => _fixture.Dispose();

    [AvaloniaTheory]
    [InlineData(PhysicalKey.C, _ctrl, "mock-password", UiText.CopiedPassword)]
    [InlineData(PhysicalKey.B, _ctrl, "alex.example", UiText.CopiedUserName)]
    [InlineData(PhysicalKey.U, _ctrlShift, "https://mail.example.com", UiText.CopiedAddress)]
    public async Task A_key_copies_a_field_and_tells_it(
        PhysicalKey key,
        RawInputModifiers held,
        string expected,
        UiText told
    )
    {
        await Open();
        var focused = _fixture.Focused;

        _fixture.Press(key, held);
        await Wait.Until(() => Countdown.IsVisible);

        Assert.Equal(expected, await _fixture.Clipboard.PasteAsync());
        var overlay = _fixture.Window.Overlay;
        Assert.True(overlay.IsVisible);
        Assert.Equal(Messages.Get(told), overlay.Text);
        Assert.StartsWith(Messages.Get(told), Countdown.Text);
        // It is in the way of nothing.
        Assert.Same(focused, _fixture.Focused);
        Assert.False(overlay.IsHitTestVisible);
        _fixture.Layout();
        var middle = overlay.TranslatePoint(new Point(10, 10), _fixture.Window)!.Value;
        Assert.False(
            _fixture.Window.InputHitTest(middle) is Visual hit
                && (hit == overlay || overlay.IsVisualAncestorOf(hit))
        );
    }

    /// <summary>D132: the keys of MacPass beside those of KeePass.</summary>
    [AvaloniaTheory]
    [InlineData(RawInputModifiers.Meta, "mock-password")]
    [InlineData(RawInputModifiers.Meta | RawInputModifiers.Alt, "mock-password")]
    [InlineData(RawInputModifiers.Meta | RawInputModifiers.Shift, "alex.example")]
    public async Task On_macOS_the_keys_of_MacPass_copy_too(RawInputModifiers held, string expected)
    {
        _fixture.Dispose();
        _fixture = new DatabaseFixture(os: new MacTraits());
        await _fixture.Choose(_fixture.Write("mock.kdbx", Content()), RawInputModifiers.Meta);
        await _fixture.Unlock();
        await Select();

        _fixture.Press(PhysicalKey.C, held);
        await Wait.Until(() => Countdown.IsVisible);

        Assert.Equal(expected, await _fixture.Clipboard.PasteAsync());
    }

    /// <summary>The time is over while another program has the clipboard of Windows open.</summary>
    [AvaloniaFact]
    public async Task On_Windows_a_held_clipboard_is_told_and_cleared_later()
    {
        _fixture.Dispose();
        var clock = new TimerClock();
        _fixture = new DatabaseFixture(clock, new WindowsTraits());
        await Open();
        _fixture.Press(PhysicalKey.C, _ctrl);
        await Wait.Until(() => Countdown.IsVisible);
        _fixture.Clipboard.Render();
        _fixture.Clipboard.IsHeld = true;
        var notice = _fixture.Window.FindControl<TextBlock>("NoticeText")!;

        await Until(UiText.NoticeNotCleared);
        Assert.Equal("mock-password", _fixture.Clipboard.Rendered);
        _fixture.Clipboard.IsHeld = false;
        await Until(UiText.NoticeClearedLater);

        Assert.Null(_fixture.Clipboard.Rendered);

        Task Until(UiText text) =>
            Wait.Until(() =>
            {
                clock.Advance(TimeSpan.FromSeconds(1));
                return notice.Text == Messages.Get(text);
            });
    }

    [AvaloniaFact]
    public async Task The_buttons_copy_each_field_and_have_names()
    {
        await Open();
        (FieldPlace Place, string Name, string Value)[] expected =
        [
            (new(FieldKind.UserName), "User name", "alex.example"),
            (new(FieldKind.Password), "Password", "mock-password"),
            (new(FieldKind.Address), "Address", "https://mail.example.com"),
            (new(FieldKind.Notes), "Notes", "one\ntwo"),
            (new(FieldKind.Other, 0), "Recovery code", "mock-code"),
            (new(FieldKind.Other, 1), "Port", "993"),
        ];
        foreach (var (place, name, value) in expected)
        {
            var row = Parts.Row(place)!;
            Assert.Equal($"Copy: {name}", Name(row.Copy));
            Assert.Equal(
                row.Show is not null,
                place.Kind is FieldKind.Password || name == "Recovery code"
            );

            _fixture.Click(row.Copy, 5, 5);
            await Wait.Until(async () =>
                (await _fixture.Clipboard.PasteAsync())?.ReplaceLineEndings("\n") == value
            );
        }
    }

    [AvaloniaTheory]
    [InlineData(1, "alex.example")]
    [InlineData(2, "https://mail.example.com")]
    [InlineData(3, "2026-12-18")]
    public async Task A_double_click_copies_the_cell(int column, string expected)
    {
        await Open();
        var line = _fixture.Entries.Lines.First(each => each.Index == 0);
        var x = _fixture.Entries.Widths.Start(column) + 5;

        _fixture.Click(line, x, line.Bounds.Height / 2, count: 2);
        await Wait.Until(() => Countdown.IsVisible);

        Assert.Equal(expected, await _fixture.Clipboard.PasteAsync());
    }

    [AvaloniaFact]
    public async Task A_double_click_on_the_title_copies_nothing()
    {
        await Open();
        var line = _fixture.Entries.Lines.First(each => each.Index == 0);
        _fixture.Click(line, 60, line.Bounds.Height / 2, count: 2);
        // A copy that comes later is the first one.
        _fixture.Press(PhysicalKey.B, _ctrl);
        await Wait.Until(() => Countdown.IsVisible);

        Assert.Equal("alex.example", await _fixture.Clipboard.PasteAsync());
    }

    /// <summary>In a text field the key is that of the system for the selected text.</summary>
    [AvaloniaFact]
    public async Task In_the_field_for_the_search_Ctrl_C_copies_its_text()
    {
        await Open();
        _fixture.Press(PhysicalKey.F, _ctrl);
        _fixture.Type("mail");
        _fixture.Press(PhysicalKey.A, _ctrl);

        _fixture.Press(PhysicalKey.C, _ctrl);
        // A copy that comes later is the first one.
        _fixture.Press(PhysicalKey.B, _ctrl);
        await Wait.Until(() => Countdown.IsVisible);

        Assert.Equal("alex.example", await _fixture.Clipboard.PasteAsync());
        Assert.Equal(1, _fixture.Clipboard.Puts);
    }

    [AvaloniaFact]
    public async Task In_the_field_for_the_password_Ctrl_C_does_nothing()
    {
        await _fixture.Choose(_fixture.Write("mock.kdbx", Content()));
        _fixture.Type("typed");

        _fixture.Press(PhysicalKey.C, _ctrl);
        Dispatcher.UIThread.RunJobs();

        Assert.Null(_fixture.Clipboard.Data);
        Assert.Null(_fixture.Window.Overlay.Text);
    }

    [AvaloniaFact]
    public async Task The_message_fades_by_itself()
    {
        await Open();
        _fixture.Press(PhysicalKey.B, _ctrl);
        await Wait.Until(() => _fixture.Window.Overlay.IsVisible);

        await Gone();

        Assert.Null(_fixture.Window.Overlay.Text);
        Assert.Equal(1, _fixture.Window.Overlay.Opacity);
        // The same one can come again.
        _fixture.Press(PhysicalKey.B, _ctrl);
        await Wait.Until(() => _fixture.Window.Overlay.IsVisible);
    }

    [AvaloniaFact]
    public async Task A_password_shows_as_a_picture_and_never_as_a_text()
    {
        await Open();
        var row = Parts.Row(new FieldPlace(FieldKind.Password))!;
        var hidden = Picture(row);

        _fixture.Click(row.Show!, 5, 5);
        await Wait.Until(() => row.Shown is not null);
        _fixture.Layout();

        Assert.NotEqual(hidden, Picture(row));
        Assert.Equal("Hide: Password", Name(row.Show!));
        Assert.DoesNotContain("mock-password", _fixture.AllText());
        var peers = Peers(ControlAutomationPeer.CreatePeerForElement(_fixture.Window)).ToList();
        Assert.Contains(peers, peer => peer.GetName() == Messages.Get(UiText.ShownValue));
        Assert.DoesNotContain(peers, peer =>
            (peer.GetName() + peer.GetHelpText()).Contains("mock-password")
        );

        _fixture.Click(row.Show!, 5, 5);

        Assert.Null(row.Shown);
        Assert.Equal("Show: Password", Name(row.Show!));
        _fixture.Layout();
        Assert.Equal(hidden, Picture(row));
    }

    /// <summary>A long value takes more lines, each character once, and the lines follow the width.</summary>
    [AvaloniaFact]
    public void A_long_value_wraps()
    {
        var text = string.Concat(Enumerable.Repeat("Wi1l", 100)) + "\nend";
        using var value = new Core.Security.SecretText(text);
        var shown = new ShownSecret(value);
        var window = new Window
        {
            Content = shown,
            Width = 300,
            Height = 800,
        };
        window.Show();
        window.UpdateLayout();

        var narrow = shown.Lines;
        Assert.InRange(narrow, 5, 60);
        Assert.Equal(text.Length, shown.Children.OfType<SecretPresenter>().Sum(line => line.Count));
        window.Width = 600;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Assert.InRange(shown.Lines, 2, narrow - 1);

        window.Close();
        Assert.Throws<ObjectDisposedException>(() => value.Span.Length);
    }

    [AvaloniaTheory]
    [InlineData("lock")]
    [InlineData("tab")]
    [InlineData("entry")]
    [InlineData("close")]
    public async Task A_value_that_shows_is_cleared(string how)
    {
        await Open();
        _fixture.Run(CommandId.ShowPassword);
        var row = Parts.Row(new FieldPlace(FieldKind.Password))!;
        await Wait.Until(() => row.Shown is not null);
        var shown = row.Shown!;
        _fixture.Layout();
        Assert.Equal(1, shown.Lines);

        switch (how)
        {
            case "lock":
                _fixture.Press(PhysicalKey.L, _ctrl);
                break;
            case "tab":
                await _fixture.Choose(_fixture.Write("other.kdbx", Content()));
                break;
            case "entry":
                _fixture.Entries.Choose(1);
                break;
            default:
                _fixture.Press(PhysicalKey.W, _ctrl);
                break;
        }

        Assert.Equal(0, shown.Lines);
        Assert.Null(row.Shown);
    }

    [AvaloniaFact]
    public async Task A_lock_takes_the_value_and_the_message_away()
    {
        await Open();
        _fixture.Press(PhysicalKey.C, _ctrl);
        await Wait.Until(() => Countdown.IsVisible);

        _fixture.Press(PhysicalKey.L, _ctrl);
        await Wait.Until(() => _fixture.Clipboard.Data is null);

        Assert.False(Countdown.IsVisible);
        Assert.False(_fixture.Window.Overlay.IsVisible);
        Assert.Null(_fixture.Window.Overlay.Text);
    }

    [AvaloniaFact]
    public async Task The_exit_clears_the_clipboard_before_the_window_goes()
    {
        await Open();
        _fixture.Press(PhysicalKey.C, _ctrl);
        await Wait.Until(() => Countdown.IsVisible);
        var wasCleared = false;
        _fixture.Window.Closed += (_, _) => wasCleared = _fixture.Clipboard.Data is null;

        _fixture.Window.KeyPressQwerty(PhysicalKey.Q, _ctrl);
        await Wait.Until(() => !_fixture.Window.IsVisible);

        Assert.True(wasCleared);
    }

    [AvaloniaFact]
    public async Task Ctrl_Tab_goes_through_the_tabs()
    {
        await _fixture.Open(Content(), "one.kdbx");
        var one = _fixture.Tab;
        await _fixture.Open(Content(), "two.kdbx");
        var two = _fixture.Tab;

        _fixture.Press(PhysicalKey.Tab, _ctrl);
        Assert.Same(one, _fixture.Tab);
        _fixture.Press(PhysicalKey.Tab, _ctrlShift);

        Assert.Same(two, _fixture.Tab);
    }

    private async Task Open()
    {
        await _fixture.Open(Content());
        await Select();
    }

    private async Task Select()
    {
        _fixture.Press(PhysicalKey.ArrowDown);
        await Wait.Until(() => _fixture.Tab.Panes.Details.Parts is not null);
        _fixture.Layout();
    }

    private static byte[] Content() =>
        MockContent.With(
            "<Entry>"
                + "<Times><LastModificationTime>2026-12-18T12:00:00Z</LastModificationTime></Times>"
                + MockContent.Field("Title", "1 Mail")
                + MockContent.Field("UserName", "alex.example")
                + MockContent.Field("Password", "mock-password", isProtected: true)
                + MockContent.Field("URL", "https://mail.example.com")
                + MockContent.Field("Notes", "one\ntwo")
                + MockContent.Field("Recovery code", "mock-code", isProtected: true)
                + MockContent.Field("Port", "993")
                + "</Entry>"
                + MockContent.Entry("2 Other")
        );

    private async Task Gone() =>
        await Wait.Until(
            () => Task.FromResult(!_fixture.Window.Overlay.IsVisible),
            () => "the end of the message",
            () => AvaloniaHeadlessPlatform.ForceRenderTimerTick(10)
        );

    private static string Name(Control control) =>
        ControlAutomationPeer.CreatePeerForElement(control).GetName();

    private string Picture(Visual part)
    {
        _fixture.Layout();
        using var frame = _fixture.Window.CaptureRenderedFrame()!;
        var place = part.TranslatePoint(default, _fixture.Window)!.Value;
        using var locked = frame.Lock();
        const int width = 120 * 4;
        var bytes = new byte[width * (int)part.Bounds.Height];
        for (var y = 0; y < (int)part.Bounds.Height; y++)
        {
            Marshal.Copy(
                locked.Address + (((int)place.Y + y) * locked.RowBytes) + ((int)place.X * 4),
                bytes,
                y * width,
                width
            );
        }
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    private static IEnumerable<AutomationPeer> Peers(AutomationPeer peer) =>
        peer.GetChildren().SelectMany(Peers).Prepend(peer);
}
