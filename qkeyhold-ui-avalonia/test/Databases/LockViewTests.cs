using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using QKeyhold.App.Command;
using QKeyhold.App.View;
using QKeyhold.Ui.Databases;

namespace QKeyhold.Ui.Tests.Databases;

/// <summary>After a lock the window has no text of the database, whatever was under way.</summary>
public sealed class LockViewTests : IDisposable
{
    private const int _rounds = 20;

    /// <summary>In the title of each entry, in its details and in the name of a group.</summary>
    private const string _text = "private-mock";

    private readonly DatabaseFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    [AvaloniaFact]
    public async Task A_lock_takes_every_text_out_of_the_window()
    {
        await Open();
        _fixture.Press(PhysicalKey.ArrowDown);
        await _fixture.Details("notes of " + _text);
        var peers = Peers(ControlAutomationPeer.CreatePeerForElement(_fixture.Window)).ToList();
        Assert.Contains(peers, peer => peer.GetName().Contains(_text));
        var texts = Texts();
        Assert.NotEmpty(texts);

        _fixture.Press(PhysicalKey.L, RawInputModifiers.Control);

        CheckIsGone();
        // A screen reader can hold them longer than the window does.
        Assert.DoesNotContain(peers, peer => peer.GetName().Contains(_text));
        Assert.DoesNotContain(peers, peer => peer.GetHelpText().Contains(_text));
        Assert.Equal("mock.kdbx - QKeyhold", _fixture.Window.Title);
        peers.Clear();
        await Wait.Until(
            () => Task.FromResult(texts.TrueForAll(text => !text.IsAlive)),
            () => $"{texts.Count(text => text.IsAlive)} of {texts.Count} texts to go",
            () =>
            {
                _fixture.Layout();
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        );
    }

    /// <summary>Without the window: a lock of all also clears the tabs behind the one that shows.</summary>
    [AvaloniaFact]
    public async Task A_lock_clears_a_tab_that_does_not_show()
    {
        await Open("one.kdbx");
        _fixture.Press(PhysicalKey.ArrowDown);
        await _fixture.Details("notes of " + _text);
        var one = _fixture.Tab;
        await Open("two.kdbx");
        Assert.NotEmpty(Of(one));

        _fixture.Run(CommandId.LockAll);

        Assert.Empty(Of(one));
        Assert.Empty(Of(_fixture.Tab));
        _fixture.Press(PhysicalKey.PageUp, RawInputModifiers.Control);
        Assert.Same(one, _fixture.Tab);
        CheckIsGone();
    }

    [AvaloniaFact]
    public async Task A_lock_while_a_tooltip_shows()
    {
        await Open();
        var cell = _fixture
            .Entries.GetVisualDescendants()
            .OfType<TextCell>()
            .First(each => each.Spoken.Contains("hidden"));
        ToolTip.SetShowDelay(cell, 0);
        _fixture.Layout();
        // At the edge of the cell, above the text.
        _fixture.Window.MouseMove(cell.TranslatePoint(new Point(5, 1), _fixture.Window)!.Value);
        _fixture.Layout();
        Assert.True(ToolTip.GetIsOpen(cell));
        var tip = Assert.IsType<TextBlock>(ToolTip.GetTip(cell));
        Assert.Contains("U+200B", tip.Text);

        _fixture.Press(PhysicalKey.L, RawInputModifiers.Control);

        Assert.False(ToolTip.GetIsOpen(cell));
        Assert.Null(tip.Text);
        CheckIsGone();
    }

    /// <summary>The automatic lock of later comes while a menu is open; shortcuts do not (D121).</summary>
    [AvaloniaFact]
    public async Task A_lock_while_a_menu_is_open_leaves_the_field_usable()
    {
        await Open();
        var menu = Assert.IsType<Menu>(_fixture.Window.FindControl<Decorator>("MenuHost")!.Child);
        _fixture.Click(menu.Items.OfType<MenuItem>().First(), 5, 5);
        Assert.True(menu.IsOpen);

        _fixture.Run(CommandId.LockAll);
        CheckIsGone();
        menu.Close();
        _fixture.Layout();

        Assert.Same(_fixture.Tab.Form.Password.Box, _fixture.Focused);
        await _fixture.Cleared();
        await _fixture.Unlock();
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_lock_while_a_divider_is_dragged(bool isColumn)
    {
        await Open();
        var divider = isColumn
            ? _fixture.Tab.Panes.Entries.Header.Children.OfType<Divider>().First()
            : _fixture.Tab.Panes.Children.OfType<Divider>().First();
        _fixture.Layout();
        var start = divider.TranslatePoint(new Point(4, 8), _fixture.Window)!.Value;
        _fixture.Window.MouseMove(start);
        _fixture.Window.MouseDown(start, MouseButton.Left);
        _fixture.Window.MouseMove(start + new Point(20, 0));

        _fixture.Run(CommandId.Lock);
        _fixture.Layout();
        _fixture.Window.MouseMove(start + new Point(60, 0));
        _fixture.Window.MouseUp(start + new Point(60, 0), MouseButton.Left);

        CheckIsGone();
        await _fixture.Cleared();
        await _fixture.Unlock();
    }

    /// <summary>The place of the lock moves through the unlock, the sort and the reading of an entry.</summary>
    [AvaloniaTheory]
    [InlineData("unlock")]
    [InlineData("sort")]
    [InlineData("read")]
    [InlineData("scroll")]
    public async Task A_lock_in_the_middle_of_work(string work)
    {
        await _fixture.Choose(_fixture.Write("mock.kdbx", Content()));
        for (var round = 0; round < _rounds; round++)
        {
            _fixture.Type(Kdbx.Tests.Support.Fixture.Password);
            _fixture.Press(PhysicalKey.Enter);
            if (work != "unlock")
            {
                await _fixture.Until(TabState.Open);
            }
            switch (work)
            {
                case "sort":
                    _fixture.Click(
                        _fixture.Tab.Panes.Entries.Header.Children.OfType<Button>().ElementAt(1),
                        12,
                        12
                    );
                    break;
                case "read":
                    _fixture.Press(PhysicalKey.ArrowDown);
                    break;
                case "scroll":
                    _fixture.Press(PhysicalKey.End);
                    break;
            }
            // Without a fixed time: each round has done a little more when the lock comes.
            for (var i = 0; i < round; i++)
            {
                await Task.Yield();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            }

            _fixture.Press(PhysicalKey.L, RawInputModifiers.Control);

            Assert.Equal(TabState.Locked, _fixture.Tab.Header.State);
            CheckIsGone();
            await _fixture.Cleared();
            _fixture.Layout();
            CheckIsGone();
        }
    }

    [AvaloniaFact]
    public async Task Closing_the_window_clears_it_too()
    {
        await Open();
        var tab = _fixture.Tab;

        _fixture.Window.KeyPressQwerty(PhysicalKey.Q, RawInputModifiers.Control);

        Assert.Empty(Of(tab));
        await _fixture.Cleared();
    }

    /// <summary>The answer to a sleep waits for it: the system would show the last picture at the wake.</summary>
    [AvaloniaFact]
    public async Task The_picture_of_the_locked_window_is_awaited()
    {
        await Open();
        _fixture.Layout();
        _fixture.Run(CommandId.LockAll);

        var drawn = _fixture.Window.DrawAsync();

        Assert.False(drawn.IsCompleted);
        Assert.Empty(Of(_fixture.Window));
        await Wait.Until(
            () => Task.FromResult(drawn.IsCompletedSuccessfully),
            () => "the picture",
            () => AvaloniaHeadlessPlatform.ForceRenderTimerTick(1)
        );
    }

    private async Task Open(string name = "mock.kdbx") => await _fixture.Open(Content(), name);

    private static byte[] Content() =>
        MockContent.With(
            MockContent.Entry(
                "000 hidden\u200b " + _text,
                more: MockContent.Field("Notes", $"notes of {_text}")
            )
                + string.Concat(
                    Enumerable
                        .Range(0, 200)
                        .Select(i =>
                            MockContent.Entry(
                                $"{i:D3} {_text}",
                                $"user of {_text} {i % 7}",
                                $"https://{_text}.example.com",
                                more: MockContent.Field("Notes", $"notes of {_text}")
                                    + $"<Tags>{_text}</Tags>"
                            )
                        )
                )
                + MockContent.Group("group " + _text, 48, "")
        );

    /// <summary>The strings in the window.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private List<WeakReference> Texts() =>
        [.. Of(_fixture.Window).Select(text => new WeakReference(text))];

    private static IEnumerable<string> Of(Visual root) =>
        root.GetVisualDescendants()
            .Prepend(root)
            .OfType<TextBlock>()
            .Select(block => block.Text ?? "")
            .Where(text => text.Contains(_text));

    private void CheckIsGone()
    {
        Assert.Empty(Of(_fixture.Window));
        _fixture.Layout();
        Assert.Empty(Of(_fixture.Window));
        Assert.DoesNotContain(_text, _fixture.Window.Title);
        Assert.Empty(_fixture.Entries.Lines);
        Assert.Empty(_fixture.Groups.Lines);
        Assert.Empty(_fixture.Window.GetVisualDescendants().OfType<DetailsParts>());
        Assert.DoesNotContain(
            Peers(ControlAutomationPeer.CreatePeerForElement(_fixture.Window)),
            peer => peer.GetName().Contains(_text)
        );
    }

    private static IEnumerable<AutomationPeer> Peers(AutomationPeer peer) =>
        peer.GetChildren().SelectMany(Peers).Prepend(peer);
}
