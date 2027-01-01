using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using QKeyhold.App.Command;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Ui.Databases;
using QKeyhold.Ui.Icons;

namespace QKeyhold.Ui.Tests.Databases;

/// <summary>
/// The smallest window: a title keeps room beside its mark, the selected tab shows with its button, and the
/// levels of the groups stay apart. In both layouts, also with a larger font.
/// </summary>
public sealed class NarrowViewTests : IDisposable
{
    private static readonly string _word = Messages.Get(UiText.EntryExpired);

    private static readonly string[] _titles =
    [
        "Everything",
        "Everything that a long title can say",
        "Map",
    ];

    private readonly DatabaseFixture _fixture = new();

    /// <summary>The place of the details, and the size of the font.</summary>
    public static TheoryData<CommandId, double> Looks =>
        new MatrixTheoryData<CommandId, double>(
            [CommandId.DetailsRight, CommandId.DetailsBelow],
            [14, 20]
        );

    public void Dispose() => _fixture.Dispose();

    [AvaloniaTheory]
    [MemberData(nameof(Looks))]
    public async Task A_title_keeps_room_beside_the_mark(CommandId layout, double font)
    {
        await Open(layout, font, Groups(1) + Entries());
        if (layout == CommandId.DetailsBelow || font > 14)
        {
            // Lower, the search and the headers of the columns leave no room for a whole row.
            _fixture.Resize(480, 480);
        }

        foreach (var title in _titles)
        {
            // The window has room for a few rows.
            _fixture.Entries.Choose(Array.IndexOf(_titles, title));
            _fixture.Layout();
            var line = _fixture.Entries.Lines.Single(each =>
                each.Spoken.StartsWith($"{title}, ", StringComparison.Ordinal)
            );
            Assert.StartsWith($"{title}, {_word}", line.Spoken, StringComparison.Ordinal);
            var cell = Cell(line);
            CheckRoom(cell);
            if (!Shows<Border>(cell))
            {
                // Without the word the tooltip has it.
                Point(cell);
                await Wait.Until(
                    () =>
                        Task.FromResult(
                            Tip(cell)?.StartsWith(_word, StringComparison.Ordinal) == true
                        ),
                    () => $"the tooltip of {title}: {Tip(cell)}"
                );
                Assert.Contains(title, Tip(cell) + cell.Line.Text, StringComparison.Ordinal);
                Point(_fixture.Groups);
                await Wait.Until(() => !ToolTip.GetIsOpen(cell));
            }
        }

        // The heading of the details.
        _fixture.Entries.Choose(0);
        await _fixture.Details("Notes of this entry");
        var heading = _fixture
            .Tab.Panes.Details.GetVisualDescendants()
            .OfType<TextCell>()
            .First(each => each.Classes.Contains("heading"));
        CheckRoom(heading);
        Assert.EndsWith(
            $", {_word}",
            ControlAutomationPeer.CreatePeerForElement(heading).GetName(),
            StringComparison.Ordinal
        );
    }

    /// <summary>The word shows where there is room, then the sign, then nothing.</summary>
    [AvaloniaFact]
    public void The_mark_gives_way_in_steps()
    {
        var cell = new TextCell();
        cell.Show(new ShownText("A title of some words"), isExpired: true);
        var host = new Window { Content = new StackPanel { Children = { cell } } };
        host.Show();
        var steps = new List<string>();
        for (var width = 400; width > 0; width -= 2)
        {
            cell.Width = width;
            // A text that found no time is laid out in a later turn.
            do
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                host.UpdateLayout();
            } while (TextTurn.IsAwaited);
            var step =
                Shows<Border>(cell) ? "word"
                : Shows<IconView>(cell) ? "sign"
                : "none";
            if (steps.LastOrDefault() != step)
            {
                steps.Add(step);
            }
            CheckRoom(cell);
        }

        Assert.Equal(["word", "sign", "none"], steps);
        host.Close();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Looks))]
    public async Task The_selected_tab_shows_with_its_button(CommandId layout, double font)
    {
        await Open(layout, font, Groups(1));
        for (var i = 0; i < 4; i++)
        {
            await _fixture.Open(MockContent.Personal(), $"mock file {i} with a long name.kdbx");
            // The new tab is the last one.
            CheckTab();
        }

        for (var i = 0; i < 6; i++)
        {
            _fixture.Press(PhysicalKey.PageUp, RawInputModifiers.Control);
            CheckTab();
        }
        _fixture.Resize(900, 400);
        _fixture.Resize(480, 320);
        CheckTab();
        // The sign of a lock makes the head wider.
        _fixture.Press(PhysicalKey.L, RawInputModifiers.Control);
        CheckTab();

        // The user can look at the other tabs.
        var scroll = _fixture.View.FindControl<ScrollViewer>("TabScroll")!;
        var before = scroll.Offset.X;
        var place = scroll.TranslatePoint(new Point(40, 10), _fixture.Window)!.Value;
        _fixture.Window.MouseMove(place);
        _fixture.Window.MouseWheel(place, new Vector(0, before > 0 ? 1 : -1));
        _fixture.Layout();
        Assert.True(before != scroll.Offset.X, $"{before} {scroll.Extent} {scroll.Viewport}");
    }

    [AvaloniaTheory]
    [MemberData(nameof(Looks))]
    public async Task The_levels_of_the_groups_stay_apart(CommandId layout, double font)
    {
        await Open(layout, font, Groups(3));

        var starts = Starts();
        Assert.Equal(4, starts.Count);
        Assert.All(starts.Zip(starts.Skip(1)), pair => Assert.True(pair.Second - pair.First >= 4));
        Assert.All(_fixture.Groups.Lines.Take(5), line => CheckRoom(Cell(line)));
        // The same place for every group of a level, whatever number of entries it has.
        Assert.Equal(starts[1], Starts(row: 4)[0]);

        _fixture.Resize(1200, 600);
        starts = Starts();
        Assert.All(starts.Zip(starts.Skip(1)), pair => Assert.True(pair.Second - pair.First >= 8));
    }

    private static string Entries() =>
        MockContent.Entry(
            "Everything",
            "alex",
            "https://mock.example.com",
            times: MockContent.Expiry("2026-01-31"),
            more: MockContent.Field("Notes", "Notes of this entry")
        )
        + MockContent.Entry(
            "Everything that a long title can say",
            "alex",
            times: MockContent.Expiry("2026-01-31")
        )
        + MockContent.Entry("Map", times: MockContent.Expiry("2026-01-31"));

    /// <summary>Groups in one another, and one more beside the first with many entries.</summary>
    private static string Groups(int levels)
    {
        var inner = "";
        for (var level = levels; level > 0; level--)
        {
            inner = MockContent.Group($"Level {level}", 1, inner, isOpen: true);
        }
        var many = string.Concat(
            Enumerable.Range(0, levels == 1 ? 0 : 1200).Select(i => MockContent.Entry($"Mock {i}"))
        );
        return inner + MockContent.Group("Beside", 1, many);
    }

    private async Task Open(CommandId layout, double font, string content)
    {
        _fixture.Window.FontSize = font;
        _fixture.Resize(480, 320);
        await _fixture.Open(MockContent.With(content));
        _fixture.Run(layout);
        _fixture.Layout();
    }

    private List<double> Starts(int row = 0) =>
        [
            .. _fixture
                .Groups.Lines.OrderBy(line => line.Index)
                .Skip(row)
                .Take(4)
                .Select(line => Cell(line).Bounds.Left),
        ];

    private static TextCell Cell(RowView line) => line.Children.OfType<TextCell>().First();

    private static bool Shows<T>(TextCell cell)
        where T : Control => cell.Children.OfType<T>().Any(each => each.IsVisible);

    /// <summary>
    /// The text has room for some letters, or for all it has, or the whole cell; and nothing is past the edge.
    /// </summary>
    private static void CheckRoom(TextCell cell)
    {
        var line = cell.Line;
        var isWhole = line.TextLayout.TextLines.All(each => !each.HasCollapsed);
        Assert.True(
            isWhole
                || line.Bounds.Width >= line.FontSize * 3
                || !cell.Children.Skip(1).Any(each => each.IsVisible),
            $"'{line.Text}' has {line.Bounds.Width} of {cell.Bounds.Width}"
        );
        Assert.All(cell.Children.Where(each => each.IsVisible), each =>
            Assert.True(each.Bounds.Right <= cell.Bounds.Width + 0.5)
        );
    }

    /// <summary>The end of the selected head, where its button is, is in the row, and its start if it fits.</summary>
    private void CheckTab()
    {
        _fixture.Layout();
        var scroll = _fixture.View.FindControl<ScrollViewer>("TabScroll")!;
        var head = _fixture.View.Heads.Single(each => each.Tab == _fixture.Tab);
        Assert.True(head.IsSelected);
        var button = head.GetVisualDescendants().OfType<Button>().Single();
        var left = button.TranslatePoint(default, scroll)!.Value.X;
        Assert.InRange(left, 0, scroll.Bounds.Width - button.Bounds.Width);
        if (head.Bounds.Width <= scroll.Bounds.Width)
        {
            Assert.InRange(
                head.TranslatePoint(default, scroll)!.Value.X,
                -0.5,
                scroll.Bounds.Width - head.Bounds.Width + 0.5
            );
        }
    }

    private void Point(Visual target) =>
        _fixture.Window.MouseMove(target.TranslatePoint(new Point(3, 3), _fixture.Window)!.Value);

    private string? Tip(TextCell cell)
    {
        _fixture.Layout();
        return ToolTip.GetIsOpen(cell) ? (ToolTip.GetTip(cell) as TextBlock)?.Text : null;
    }
}
