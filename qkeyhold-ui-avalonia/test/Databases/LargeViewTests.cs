using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using QKeyhold.App.Command;
using QKeyhold.App.View;
using QKeyhold.Ui.Databases;

namespace QKeyhold.Ui.Tests.Databases;

/// <summary>Large databases, and names made to be a burden.</summary>
public sealed class LargeViewTests(ITestOutputHelper output) : IDisposable
{
    private const int _entries = 100_000;

    private readonly DatabaseFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    /// <summary>Run it by hand below a load of 12; the bound of 50 ms holds for each step.</summary>
    [AvaloniaFact(Explicit = true)]
    public async Task Times_with_100_000_entries()
    {
        _fixture.Resize(1280, 1000);
        await _fixture.Open(MockContent.Large(_entries));
        for (var round = 0; round < 3; round++)
        {
            Tell("scroll by a line", 50, i => _fixture.Entries.Offset = new Vector(0, i * 28));
            Tell("scroll by a page", 50, _ => Key(PhysicalKey.PageDown));
            Tell("to the end and back", 10, i =>
                Key(i % 2 == 0 ? PhysicalKey.End : PhysicalKey.Home)
            );
            Tell("drag of the scroll bar", 50, i =>
                _fixture.Entries.Offset = new Vector(0, i * 20_011.0)
            );
            Tell("change of the group", 10, i => _fixture.Groups.Choose(i % 2 == 0 ? 3 : 0));
            Tell("close and open the root", 4, _ => _fixture.Groups.Toggle(0));
            Tell("width of the window", 30, i => Size(900 + (i * 13), 1000));
            Tell("height of the window", 30, i => Size(1280, 600 + (i * 13)));
            Tell("layout of the details", 4, i =>
                _fixture.Run(i % 2 == 0 ? CommandId.DetailsBelow : CommandId.DetailsRight)
            );
        }
        foreach (var text in new[] { "m", "mo", "mock 1", "mock 12", "host 977", "nothing" })
        {
            await SearchAsync(text, isPattern: false);
        }
        foreach (var text in new[] { "^mock.*7$", "host-(1|2)+3" })
        {
            await SearchAsync(text, isPattern: true);
        }
        Tell("lock", 1, _ => Key(PhysicalKey.L, KeyModifiers.Control));
    }

    [AvaloniaFact]
    public async Task Only_rows_on_the_screen_exist()
    {
        _fixture.Resize(1280, 800);
        await _fixture.Open(MockContent.Large(20_000));
        Check();

        for (var i = 0; i < 40; i++)
        {
            Wheel(-5);
            Check();
        }
        var first = _fixture.Entries.Lines.Min(line => line.Index);
        Assert.Equal(40 * 5 * 3, first);
        _fixture.Press(PhysicalKey.End);
        Check();
        Assert.Equal(19_999, _fixture.Entries.Lines.Max(line => line.Index));
        _fixture.Resize(1280, 400);
        Check();

        void Check()
        {
            _fixture.Layout();
            var panel = _fixture.Entries;
            var room = (int)Math.Ceiling(panel.Bounds.Height / 28) + 1;
            Assert.InRange(panel.Lines.Count(), room - 2, room);
            Assert.InRange(panel.Children.Count, room - 2, 40);
            // Each row once, without a gap.
            var shown = panel.Lines.Select(line => line.Index).Order().ToList();
            Assert.Equal(Enumerable.Range(shown[0], shown.Count), shown);
            Assert.All(panel.Lines, line =>
                Assert.Equal((line.Index * 28) - panel.Offset.Y, line.Bounds.Y, 0.1)
            );
        }
    }

    /// <summary>The focus stays in the table when its row leaves the screen, and comes back with it.</summary>
    [AvaloniaFact]
    public async Task The_focus_survives_a_scroll()
    {
        await _fixture.Open(MockContent.Large(2000));
        _fixture.Press(PhysicalKey.ArrowDown);
        Assert.Equal(0, Assert.IsType<EntryLine>(_fixture.Focused).Index);

        Wheel(-50);
        _fixture.Layout();
        Assert.Same(_fixture.Entries, _fixture.Focused);
        Wheel(50);
        _fixture.Layout();
        Assert.Equal(0, Assert.IsType<EntryLine>(_fixture.Focused).Index);
        Wheel(-50);
        _fixture.Layout();
        _fixture.Press(PhysicalKey.ArrowDown);

        Assert.Equal(1, Assert.IsType<EntryLine>(_fixture.Focused).Index);
    }

    /// <summary>The line with the focus can be one that the next place has no row for.</summary>
    [AvaloniaFact]
    public async Task The_focus_survives_a_jump_in_a_window_of_any_height()
    {
        await _fixture.Open(MockContent.Large(2000));
        _fixture.Press(PhysicalKey.ArrowDown);
        for (var height = 500; height < 800; height += 28)
        {
            _fixture.Resize(1280, height);
            foreach (var (key, row) in new[] { (PhysicalKey.End, 1999), (PhysicalKey.Home, 0) })
            {
                Key(key);
                _fixture.Window.UpdateLayout();
                Assert.Equal(row, Assert.IsType<EntryLine>(_fixture.Focused).Index);
            }
        }
    }

    /// <summary>The rows come before the first layout, when the height is not known.</summary>
    [AvaloniaFact]
    public void A_row_selected_before_the_first_layout_is_on_the_screen()
    {
        var list = new EntryList { Widths = ColumnWidths.Fit(600, new(), isNarrow: false) };
        list.Show(new Rows(), 0);
        list.ScrollTo(0);
        var window = new Window { Content = new ScrollViewer { Content = list } };
        window.Show();
        window.UpdateLayout();
        Assert.Equal(0, list.Lines.Min(line => line.Index));
        window.Close();
    }

    private sealed class Rows : IRows<EntryRow>
    {
        public int Count => 1000;

        public EntryRow this[int index] => EntryRow.Empty;
    }

    [AvaloniaFact]
    public async Task The_selected_row_stays_on_a_smaller_screen()
    {
        _fixture.Resize(1280, 800);
        await _fixture.Open(MockContent.Large(2000));
        for (var i = 0; i < 20; i++)
        {
            _fixture.Press(PhysicalKey.ArrowDown);
        }

        _fixture.Resize(1280, 400);

        Assert.Equal(19, Assert.IsType<EntryLine>(_fixture.Focused).Index);
        Assert.True(((EntryLine)_fixture.Focused!).Bounds.Bottom <= _fixture.Entries.Bounds.Height);
    }

    [AvaloniaFact]
    public async Task Hostile_names_stay_in_their_line()
    {
        var hidden = string.Concat(Enumerable.Repeat("\u202e\u200b", 5000));
        string[] names =
        [
            new('W', 100_000),
            "a" + hidden,
            "\u05e9\u05dc\u05d5\u05dd \u0645\u0631\u062d\u0628\u0627 mixed",
            "line\nbreak\ttab",
            string.Concat(Enumerable.Repeat("\u0e01\u0e49\u0e49\u0e49\u0e49\u0e49\u0e49", 50)),
            "",
        ];
        await _fixture.Open(
            MockContent.With(
                string.Concat(
                    names.Select(name =>
                        MockContent.Entry(
                            name,
                            name,
                            "https://" + name,
                            more: $"<Tags>{System.Security.SecurityElement.Escape(names[0])}</Tags>"
                                + MockContent.Field("Notes", name + name)
                                + MockContent.Field("x" + name, "v")
                        ) + MockContent.Group(name, 48, "")
                    )
                )
            )
        );
        foreach (var (width, height) in new[] { (1280, 800), (900, 640), (480, 320) })
        {
            _fixture.Resize(width, height);
            foreach (var panel in new RowPanel[] { _fixture.Groups, _fixture.Entries })
            {
                Assert.NotEmpty(panel.Lines);
                Assert.All(panel.Lines, line =>
                {
                    Assert.Equal(28, line.Bounds.Height);
                    Assert.All(line.Children.Where(each => each.IsVisible), child =>
                        Assert.True(
                            child.Bounds.Right <= line.Bounds.Width + 1 || child.Bounds.Width < 1,
                            $"{child} ends at {child.Bounds.Right} of {line.Bounds.Width}"
                        )
                    );
                });
            }
        }
        Tell("details of hostile entries", names.Length, _ =>
        {
            _fixture.Press(PhysicalKey.ArrowDown);
            var index = _fixture.Entries.SelectedIndex;
            Assert.True(index >= 0);
        });
        // The small window has no room for all rows.
        _fixture.Entries.Choose(0);
        Assert.Contains("U+202E", _fixture.Spoken(_fixture.Entries)[0]);
        await _fixture.Details("U+202E");
    }

    [AvaloniaFact]
    public async Task Deep_groups_keep_room_for_their_names()
    {
        const int depth = 250;
        var groups = string.Concat(
            Enumerable
                .Range(0, depth)
                .Select(i => $"<Group><Name>Deep {i}</Name><IsExpanded>True</IsExpanded>")
        );
        await _fixture.Open(
            MockContent.With(groups + string.Concat(Enumerable.Repeat("</Group>", depth)))
        );

        _fixture.Groups.TakeFocus();
        _fixture.Layout();
        _fixture.Press(PhysicalKey.End);

        var line = (GroupLine)_fixture.Focused!;
        Assert.Equal(depth, line.Index);
        Assert.Contains($"Level {depth + 1}", line.Spoken);
        var name = line.GetVisualDescendants().OfType<TextCell>().Single();
        Assert.True(name.Bounds.Width >= 60, $"{name.Bounds}");
        Assert.True(name.Bounds.Right < line.Bounds.Width);
        _fixture.Press(PhysicalKey.ArrowLeft);
        _fixture.Press(PhysicalKey.ArrowLeft);
        Assert.Equal(depth - 1, _fixture.Groups.SelectedIndex);
        Assert.Equal(depth, _fixture.Groups.Count);
    }

    /// <summary>The most that the details of an entry show.</summary>
    [AvaloniaFact]
    public async Task The_largest_details_show()
    {
        var more =
            $"<Tags>{string.Join(';', Enumerable.Range(0, 300).Select(i => $"tag {i}"))}</Tags>"
            + MockContent.Field(
                "Notes",
                string.Concat(Enumerable.Range(0, 20_000).Select(i => i % 9 == 0 ? "\n" : "word "))
            )
            + string.Concat(Enumerable.Range(0, 300).Select(i => MockContent.Field($"f {i}", "v")));
        await _fixture.Open(MockContent.With(MockContent.Entry("One", more: more)));
        _fixture.Press(PhysicalKey.ArrowDown);
        await _fixture.Details("350 more are not shown.");
        Tell("width with the largest details", 20, i => _fixture.Tab.Width = 700 + (i * 9));
        _fixture.Layout();
        var details = _fixture.Tab.Panes.Details.Parts!;
        var parts = details
            .Row(new FieldPlace(FieldKind.Notes))!
            .GetVisualDescendants()
            .OfType<NotesView>()
            .Single()
            .Children;
        Assert.InRange(parts.Count, 10, 20);
        Assert.InRange(parts.Count(part => part.IsVisible), 1, 5);
        Tell("the largest details", 30, _ => _fixture.Tab.ShowDetails(Largest()));
    }

    /// <summary>Times the key, the time until the result, and the longest piece of work on the UI thread.</summary>
    private async Task SearchAsync(string text, bool isPattern)
    {
        var bar = _fixture.Tab.Panes.Entries.Search;
        bar.Clear();
        bar.Pattern.IsChecked = isPattern;
        var start = Stopwatch.GetTimestamp();
        bar.Box.Text = text;
        var (key, longest) = (Stopwatch.GetElapsedTime(start), TimeSpan.Zero);
        await Wait.Until(
            () => Task.FromResult(bar.Result is not null),
            () => "a result",
            () =>
            {
                var piece = Stopwatch.GetTimestamp();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                _fixture.Window.UpdateLayout();
                var time = Stopwatch.GetElapsedTime(piece);
                longest = time > longest ? time : longest;
            }
        );
        output.WriteLine(
            $"search for {text}: key {key.TotalMilliseconds:F1} ms, result after "
                + $"{Stopwatch.GetElapsedTime(start).TotalMilliseconds:F0} ms, "
                + $"longest work {longest.TotalMilliseconds:F1} ms. {bar.Result}"
        );
    }

    private static DetailsForm Largest() =>
        new()
        {
            Title = new ShownText("One"),
            Icon = 0,
            UserName = new ShownText("alex"),
            HasPassword = true,
            Address = new ShownText("https://example.invalid"),
            Notes = new ShownText("200 more are not shown."),
            Tags = [.. Enumerable.Range(0, 50).Select(i => new ShownText($"tag {i}"))],
            Expires = "",
            IsExpired = false,
            Fields =
            [
                .. Enumerable
                    .Range(0, 200)
                    .Select(i => new DetailsField(new ShownText($"f {i}"), ShownText.Hidden)),
            ],
            Attachments =
            [
                .. Enumerable
                    .Range(0, 200)
                    .Select(i => new DetailsAttachment(new ShownText($"a {i}"), "1 KB")),
            ],
            More = "",
        };

    private void Wheel(double steps)
    {
        var place = _fixture.Entries.TranslatePoint(new Point(50, 50), _fixture.Window)!.Value;
        _fixture.Window.MouseWheel(place, new Vector(0, steps));
    }

    private void Size(double width, double height)
    {
        (_fixture.Window.Width, _fixture.Window.Height) = (width, height);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    /// <summary>A key without the pictures that the test platform draws for each input.</summary>
    private void Key(PhysicalKey key, KeyModifiers held = KeyModifiers.None) =>
        ((Interactive)_fixture.Focused!).RaiseEvent(
            new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = key.ToQwertyKey(),
                KeySymbol = key.ToQwertyKeySymbol(),
                PhysicalKey = key,
                KeyModifiers = held,
            }
        );

    private void Tell(string what, int times, Action<int> action) =>
        output.WriteLine($"{what}: {_fixture.Times(times, action)}");
}
