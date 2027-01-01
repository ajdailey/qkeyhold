using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using QKeyhold.App.Command;
using QKeyhold.App.View;
using QKeyhold.Ui.Databases;

namespace QKeyhold.Ui.Tests.Databases;

/// <summary>
/// Texts that need a font or a piece of their own for each character. The toolkit takes seconds for them, in
/// which no lock could come.
/// </summary>
public sealed class HostileTextTests(ITestOutputHelper output) : IDisposable
{
    private static readonly int[] _scripts =
    [
        0x10D0,
        0x1210,
        0x13A0,
        0x1410,
        0x0E01,
        0x0C95,
        0x0B85,
        0x0995,
        0xA000,
        0x0905,
    ];

    private readonly DatabaseFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    /// <summary>Run it by hand below a load of 12; the bound of 50 ms holds for each piece of work.</summary>
    [AvaloniaTheory(Explicit = true)]
    [InlineData("plain")]
    [InlineData("scripts")]
    [InlineData("rare")]
    [InlineData("missing")]
    [InlineData("two")]
    [InlineData("numbers")]
    [InlineData("marks")]
    [InlineData("hidden")]
    [InlineData("lines")]
    public async Task Times_of_each_piece_of_work(string kind)
    {
        _fixture.Resize(1280, 1000);
        await _fixture.Choose(_fixture.Write("mock.kdbx", Content(kind)));
        _fixture.Type(Kdbx.Tests.Support.Fixture.Password);
        Key(PhysicalKey.Enter);
        await PumpAsync("open", () => _fixture.Tab.Header.State == TabState.Open);
        await PumpAsync("page", () => !TextTurn.IsAwaited);
        // The first round has the work of the compiler in it, and that of finding the fonts.
        for (var round = 1; round <= 3; round++)
        {
            await RoundAsync($"round {round}");
        }

        async Task RoundAsync(string round)
        {
            for (var page = 1; page < 4; page++)
            {
                _fixture.Entries.Offset = new Vector(0, page * 1000);
                await PumpAsync($"{round} page", () => !TextTurn.IsAwaited);
            }
            _fixture.Entries.Offset = default;
            _fixture.Entries.Choose(1);
            await PumpAsync($"{round} small entry", () => Shows("1"));
            _fixture.Entries.Choose(0);
            await PumpAsync($"{round} details", () => Shows("0") && !TextTurn.IsAwaited);
            var pane = _fixture
                .Tab.Panes.Details.GetVisualDescendants()
                .OfType<ScrollViewer>()
                .First();
            for (var place = 1; place < 6; place++)
            {
                pane.Offset = new Vector(0, place * 900);
                await PumpAsync($"{round} details at {place}", () => !TextTurn.IsAwaited);
            }
            pane.Offset = default;
            foreach (var width in new[] { 1200, 1100, 1280 })
            {
                _fixture.Window.Width = width;
                await PumpAsync($"{round} width", () => !TextTurn.IsAwaited);
            }
            _fixture.Run(CommandId.ShowPassword);
            await PumpAsync($"{round} shown password", () => Row().Shown is { Lines: > 1 });
            await PumpAsync($"{round} its lines", () => !TextTurn.IsAwaited);
            var cell = _fixture.Entries.GetVisualDescendants().OfType<TextCell>().First();
            ToolTip.SetIsOpen(cell, true);
            await PumpAsync($"{round} tooltip", () => true);
            ToolTip.SetIsOpen(cell, false);
        }

        FieldRow Row() =>
            _fixture.Tab.Panes.Details.Parts!.Row(new FieldPlace(FieldKind.Password))!;

        bool Shows(string name) =>
            _fixture
                .Tab.Panes.Details.Parts?.GetVisualDescendants()
                .OfType<TextCell>()
                // The title comes first.
                .First()
                .Spoken.StartsWith(name, StringComparison.Ordinal) == true;

        async Task PumpAsync(string what, Func<bool> until)
        {
            var (longest, step, rounds) = (0.0, "", 0);
            await Wait.Until(
                // What was just changed has its effect in the first round.
                () => Task.FromResult(rounds > 1 && until()),
                () => what,
                () =>
                {
                    // One piece: what the dispatcher has, a layout, and the picture.
                    rounds++;
                    Time("jobs", () => Dispatcher.UIThread.RunJobs(DispatcherPriority.Input));
                    Time("layout", _fixture.Window.UpdateLayout);
                    Time("picture", () => AvaloniaHeadlessPlatform.ForceRenderTimerTick(1));
                }
            );
            output.WriteLine($"{kind} {what}: longest {longest:F0} ms, {step}, {rounds} rounds");

            void Time(string name, Action work)
            {
                var start = Stopwatch.GetTimestamp();
                work();
                var time = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                (longest, step) = time > longest ? (time, name) : (longest, step);
            }
        }
    }

    /// <summary>A page of names that no font has: thousands of searches.</summary>
    [AvaloniaFact]
    public async Task A_lock_comes_in_between_the_texts_of_a_page()
    {
        _fixture.Resize(1280, 1000);
        await _fixture.Choose(_fixture.Write("mock.kdbx", Content("rare")));
        _fixture.Type(Kdbx.Tests.Support.Fixture.Password);
        Key(PhysicalKey.Enter);
        await Wait.Until(() => _fixture.Tab.Header.State == TabState.Open);
        _fixture.Window.UpdateLayout();
        Assert.True(TextTurn.IsAwaited);
        Assert.Contains(Cells(), cell => cell.Spoken.Length > 0 && cell.Line.Text is null);

        _fixture.Run(CommandId.LockAll);

        Assert.Equal(TabState.Locked, _fixture.Tab.Header.State);
        await _fixture.Cleared();
    }

    /// <summary>In the end everything shows, and what is cut or has no font has a sign.</summary>
    [AvaloniaFact]
    public async Task Each_text_shows_in_the_end()
    {
        _fixture.Resize(1280, 400);
        await _fixture.Open(Content("scripts"));
        _fixture.Layout();
        Assert.False(TextTurn.IsAwaited);

        Assert.All(Cells().Where(cell => cell.Spoken.Length > 0), cell =>
            Assert.False(string.IsNullOrEmpty(cell.Line.Text))
        );
        var long1 = Cells().First(cell => cell.Spoken.Length > 100);
        Assert.EndsWith("...", long1.Line.Text);
        Assert.True(long1.Line.Text!.Length < 40);
    }

    /// <summary>The table shows the sign for such a text, and the details have to say why.</summary>
    [AvaloniaFact]
    public async Task A_text_nobody_can_see_has_its_row_in_the_details()
    {
        await _fixture.Open(
            MockContent.With(
                MockContent.Entry(
                    "One",
                    "\u200b\u202e",
                    "\u3164",
                    more: MockContent.Field("Notes", "\u200b\u200b")
                )
            )
        );
        _fixture.Press(PhysicalKey.ArrowDown);

        await _fixture.Details("[U+200B][U+202E]");

        await _fixture.Details("[U+3164]");
        await _fixture.Details("[U+200B][U+200B]");
        foreach (var kind in new[] { FieldKind.UserName, FieldKind.Address, FieldKind.Notes })
        {
            Assert.NotNull(_fixture.Tab.Panes.Details.Parts!.Row(new FieldPlace(kind)));
        }
    }

    /// <summary>A list of recovery codes, and notes past the limit, which say so at their end alone.</summary>
    [AvaloniaTheory]
    [InlineData(400, false)]
    [InlineData(6000, true)]
    public async Task Notes_with_a_sign_in_each_line_show_to_their_end(int lines, bool isCut)
    {
        var notes = string.Concat(Enumerable.Range(0, lines).Select(i => $"\u2705 a{i}\n"));
        await _fixture.Open(
            MockContent.With(MockContent.Entry("One", more: MockContent.Field("Notes", notes)))
        );
        _fixture.Press(PhysicalKey.ArrowDown);
        await _fixture.Details("a0");
        var pane = _fixture.Tab.Panes.Details.GetVisualDescendants().OfType<ScrollViewer>().First();
        var view = pane.GetVisualDescendants().OfType<NotesView>().Single();
        for (var y = 0.0; y < pane.Extent.Height; y += 400)
        {
            pane.Offset = new Vector(0, y);
            _fixture.Layout();
        }

        var shown = string.Join('\n', view.Children.OfType<TextBlock>().Select(each => each.Text));

        Assert.Equal(isCut, shown.EndsWith(FittedText.More, StringComparison.Ordinal));
        shown = isCut ? shown[..^FittedText.More.Length] : shown;
        // Without a font for the sign another one stands in its place.
        shown = shown.Replace('\u25a1', '\u2705');
        Assert.StartsWith(shown, notes, StringComparison.Ordinal);
        Assert.True(shown.Length >= Math.Min(notes.Length - 1, 32_000));
    }

    /// <summary>The start of a computer's name can be that of another one.</summary>
    [AvaloniaTheory]
    [InlineData("https://www.bank.example.login.session-0a1b2c3d4e5f.secure.evil.invalid/")]
    [InlineData("https://bank.example:1111111111111111111111111111111111@ev%69l.evil.invalid/")]
    [InlineData("bank.example:1111111111111111111111111111111111111111@evil.invalid/bank.example")]
    [InlineData("https://bank.\u10d0\u0e01\u4e2d\u1210\u13a0\u0431\u0c95\u0b85.evil.invalid/")]
    public async Task A_cell_without_room_shows_the_end_of_a_computer(string address)
    {
        _fixture.Resize(700, 400);
        await _fixture.Open(MockContent.With(MockContent.Entry("One", "alex", address)));
        var cell = Cells()
            .Single(each => each.Spoken.Contains("invalid", StringComparison.Ordinal));
        cell.Width = 110;
        _fixture.Layout();

        var line = cell.Line.TextLayout.TextLines.Single();
        var runs = line.TextRuns.Select(run => run.Text.ToString()).ToList();

        Assert.True(
            line.HasCollapsed
                || cell.Line.Text!.StartsWith(FittedText.More, StringComparison.Ordinal),
            string.Join('|', runs)
        );
        Assert.EndsWith("evil.invalid", string.Concat(runs), StringComparison.Ordinal);
        Assert.DoesNotContain("bank.example", string.Concat(runs), StringComparison.Ordinal);
        ToolTip.SetIsOpen(cell, true);
        Assert.Contains(
            "evil.invalid",
            ((TextBlock)ToolTip.GetTip(cell)!).Text!,
            StringComparison.Ordinal
        );
    }

    /// <summary>A password of many lines makes only those near the screen.</summary>
    [AvaloniaFact]
    public async Task A_shown_password_of_many_lines_shows_those_on_the_screen()
    {
        _fixture.Resize(1280, 800);
        await _fixture.Open(
            MockContent.With(
                MockContent.Entry(
                    "One",
                    more: MockContent.Field(
                        "Password",
                        "a" + string.Concat(Enumerable.Repeat("\nb", 2000)),
                        isProtected: true
                    )
                )
            )
        );
        _fixture.Press(PhysicalKey.ArrowDown);
        await Wait.Until(() => _fixture.Tab.Panes.Details.Parts is not null);
        _fixture.Run(CommandId.ShowPassword);
        var row = _fixture.Tab.Panes.Details.Parts!.Row(new FieldPlace(FieldKind.Password))!;
        await Wait.Until(() =>
        {
            _fixture.Layout();
            return row.Shown is { Lines: 2001 };
        });
        Assert.InRange(row.Shown!.Children.Count, 20, 100);

        _fixture.Tab.Panes.Details.GetVisualDescendants().OfType<ScrollViewer>().First().Offset =
            new Vector(0, 1_000_000);
        _fixture.Layout();
        _fixture.Layout();

        Assert.Contains(row.Shown.Children, line =>
            line.Bounds.Bottom >= row.Shown.Bounds.Height - 1
        );
        Assert.InRange(row.Shown.Children.Count, 20, 200);
    }

    [AvaloniaFact]
    public void A_text_is_cut_by_its_pieces_and_a_missing_character_gets_a_sign()
    {
        var block = new TextBlock();
        var plain = new string('a', 3000);

        Assert.Same(plain, Make(plain, 3000, 2));
        Assert.Equal(new string('a', 10) + "...", Make(plain, 10, 2));
        Assert.Equal("a\u0431a...", Make("a\u0431a\u0431a\u0431", 100, 3));
        // No font has a character for this place of the alphabet, and no later search is needed.
        Assert.Equal("a\u25a1b", Make("a\U0001E0FFb", 100, 3));
        // What chooses the form of an emoji is no character of its own.
        const string heart = "\u2764\ufe0f b";
        Assert.DoesNotContain('\u25a1', Make(heart, 100, 9)![1..]);
        // In a text from right to left each number is a piece.
        Assert.EndsWith("...", Make(string.Concat(Enumerable.Repeat("\u05d01", 50)), 100, 9));
        Assert.Equal("a1b2-c3 d", Make("a1b2-c3 d", 100, 2));
        // The end stays where it matters, also with too many pieces.
        Assert.Equal("..." + new string('a', 10), MakeEnd(plain, 10, 2));
        Assert.Equal("...\u0431b", MakeEnd("a\u0431a\u0431b", 100, 3));
        Assert.Equal("...b", MakeEnd("\U0001F600b", 2, 3));
        Assert.Same(plain, MakeEnd(plain, 3000, 2));

        string? Make(string text, int length, int pieces) =>
            FittedText.Make(text, length, pieces, block, owner: null);

        string? MakeEnd(string text, int length, int pieces) =>
            FittedText.MakeEnd(text, length, pieces, block, owner: null);
    }

    private IEnumerable<TextCell> Cells() =>
        _fixture.Entries.Lines.SelectMany(line => line.Children).OfType<TextCell>();

    private void Key(PhysicalKey key) =>
        _fixture.Window.KeyPressQwerty(key, RawInputModifiers.None);

    private static byte[] Content(string kind) =>
        MockContent.With(
            MockContent.Entry(
                " 0" + Text(kind, 0, 250),
                Text(kind, 1, 4000),
                "https://" + Text(kind, 2, 4000),
                more: $"<Tags>{string.Join(';', Enumerable.Range(0, 60).Select(i => Text(kind, i + 3, 250)))}</Tags>"
                    + MockContent.Field("Notes", Text(kind, 70, 32_700))
                    + MockContent.Field("Password", Text(kind, 71, 4000))
                    + string.Concat(
                        Enumerable
                            .Range(0, 100)
                            .Select(i =>
                                MockContent.Field(
                                    $"{i}" + Text(kind, i + 80, 250),
                                    Text(kind, i + 200, 4000)
                                )
                            )
                    )
            )
                + MockContent.Entry(" 1")
                + string.Concat(
                    Enumerable
                        .Range(0, 200)
                        .Select(i =>
                            MockContent.Entry(
                                "z" + Text(kind, i + 300, 250),
                                Text(kind, i + 600, 250),
                                Text(kind, i + 900, 250)
                            )
                        )
                )
        );

    /// <summary>A text of a kind, which differs for each number.</summary>
    private static string Text(string kind, int number, int length)
    {
        var text = new StringBuilder();
        for (var i = 0; text.Length < length; i++)
        {
            var place = (number * 97) + i;
            text.Append(
                kind switch
                {
                    "scripts" => $"a{(char)(_scripts[place % 10] + (place / 10 % 20))}",
                    "rare" => new Rune(0x20000 + (place * 7 % 40_000)).ToString(),
                    "missing" =>
                        $"{new Rune(0x1E030 + (place % 60))}{new Rune(0x12480 + (place % 180))}",
                    "two" => "a\u0431",
                    "numbers" => $"\u05d0{i % 10}(",
                    "marks" => "e\u0336\u030d\u030e\u0304",
                    "lines" => "\n",
                    "hidden" => "x\u200b\u202e",
                    _ => i % 7 == 6 ? " " : "a",
                }
            );
        }
        return text.ToString(0, char.IsHighSurrogate(text[length - 1]) ? length - 1 : length);
    }
}
