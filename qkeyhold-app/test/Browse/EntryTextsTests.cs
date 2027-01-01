using QKeyhold.App.Browse;
using QKeyhold.App.Tests.Databases;
using QKeyhold.App.View;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;

namespace QKeyhold.App.Tests.Browse;

public sealed class EntryTextsTests : IDisposable
{
    private readonly EntryTexts _texts = new(new NoonClock());

    public void Dispose() => _texts.Dispose();

    [Theory]
    [InlineData("https://mail.example.com", "mail.example.com")]
    [InlineData("HTTP://mail.example.com:8080/a?b#c", "mail.example.com:8080")]
    [InlineData("https://bank.example@evil.example/", "evil.example")]
    [InlineData("https://evil.example\\@bank.example/", "evil.example")]
    [InlineData("https://a/@bank.example", "a")]
    [InlineData("https://a?@bank.example", "a")]
    [InlineData("https://a#@bank.example", "a")]
    [InlineData("https://", "")]
    [InlineData("mail.example.com/inbox", "mail.example.com/inbox")]
    [InlineData("cmd://mock --option", "cmd://mock --option")]
    [InlineData("", "")]
    public void The_table_shows_the_computer_of_a_web_address(string address, string expected) =>
        Assert.Equal(expected, Cell(EntryColumn.Address, address).Text);

    [Fact]
    public void A_long_text_is_cut_and_only_its_start_is_read()
    {
        var title = new MockText(new string('a', 5_000_000));

        var shown = _texts.Cell(Entry(title), EntryColumn.Title);

        Assert.Equal(new string('a', EntryTexts.RowLength) + "...", shown.Text);
        Assert.InRange(title.Asked, EntryTexts.RowLength, 4 * EntryTexts.RowLength);
    }

    /// <summary>Nothing says that a part is missing otherwise.</summary>
    [Fact]
    public void A_text_that_goes_on_behind_hidden_characters_is_marked_as_cut()
    {
        var shown = Cell(EntryColumn.Title, "a" + new string('\u200b', 5000) + "b");

        Assert.Equal("a...", shown.Text);
        Assert.StartsWith("a[U+200B][U+200B]", shown.Marked, StringComparison.Ordinal);
        Assert.EndsWith("...", shown.Marked, StringComparison.Ordinal);
        Assert.InRange(shown.Marked!.Length, 1, 600);
    }

    /// <summary>The path of an address is left out, which is no cut.</summary>
    [Fact]
    public void A_long_path_does_not_mark_the_computer_as_cut() =>
        Assert.Equal(
            "a.example",
            Cell(EntryColumn.Address, "https://a.example/" + new string('b', 5000)).Text
        );

    [Fact]
    public void A_name_is_cut_without_a_look_at_the_rest()
    {
        var name = EntryTexts.Name("a" + new string('\u200b', 5_000_000));

        Assert.Equal("a...", name.Text);
        // A pair of surrogates on the edge is no hidden character.
        var pairs = "a" + string.Concat(Enumerable.Repeat("\U0001F600", 1000));
        Assert.Null(EntryTexts.Name(pairs).Marked);
    }

    [Fact]
    public void Notes_keep_their_lines_and_emoji()
    {
        var notes = _texts.Notes(new MockText("a\r\n\tb \u2764\ufe0f\r\n"), isHidden: false);

        Assert.Equal("a\n b \u2764\ufe0f", notes.Text);
        Assert.Null(notes.Marked);
    }

    [Fact]
    public void The_buffer_is_clear_after_each_text_and_after_a_failure()
    {
        var buffers = new List<char[]>();
        SecretCharacters.Made.Value = buffers.Add;
        using var texts = new EntryTexts(TimeProvider.System);

        texts.Cell(Entry(new MockText("mock-title")), EntryColumn.Title);
        AssertClear();
        texts.Notes(new MockText(new string('a', 100_000)), isHidden: false);
        AssertClear();
        Assert.Throws<InvalidOperationException>(() =>
            texts.Line(new MockText("mock-line") { Fails = true }, isHidden: false)
        );
        AssertClear();
        Assert.Equal(2, buffers.Count);

        void AssertClear() =>
            Assert.All(buffers, buffer => Assert.DoesNotContain(buffer, each => each != 0));
    }

    [Fact]
    public void A_text_of_an_ended_session_is_empty()
    {
        var ended = new MockText("mock") { IsEnded = true };

        Assert.Same(ShownText.Empty, _texts.Cell(Entry(ended), EntryColumn.Title));
    }

    [Fact]
    public void A_time_at_the_edge_of_the_calendar_has_a_day()
    {
        Assert.Equal("9999-12-31", _texts.Day(DateTime.MaxValue));
        Assert.Equal("0001-01-01", _texts.Day(DateTime.MinValue));
        Assert.Equal("", _texts.Day(null));
        Assert.False(_texts.HasPassed(null));
    }

    [Theory]
    [InlineData(0, "0 bytes")]
    [InlineData(1023, "1023 bytes")]
    [InlineData(1024, "1 KB")]
    [InlineData(1025, "2 KB")]
    [InlineData(64 << 20, "64 MB")]
    [InlineData(5L << 30, "5 GB")]
    public void A_size_has_a_unit_and_is_never_too_small(long bytes, string expected) =>
        Assert.Equal(expected, EntryTexts.Size(bytes));

    [Theory]
    [InlineData(null, 0)]
    [InlineData(68, 68)]
    [InlineData(69, 0)]
    [InlineData(-1, 0)]
    public void An_icon_number_without_an_icon_gives_the_usual_one(int? number, int expected) =>
        Assert.Equal(expected, StandardIcon.Choose(number, StandardIcon.Key));

    private ShownText Cell(EntryColumn column, string text) =>
        _texts.Cell(Entry(new MockText(text)), column);

    private static EntryItem Entry(IPrivateText text) =>
        new()
        {
            Index = 0,
            Group = 0,
            Title = text,
            Address = text,
        };
}

/// <summary>A text that is no secret.</summary>
internal sealed class MockText(string text) : IPrivateText
{
    /// <summary>The largest room a call has offered.</summary>
    internal int Asked { get; private set; }

    internal bool IsEnded { get; init; }

    /// <summary>Whether a call fails after it has copied.</summary>
    internal bool Fails { get; init; }

    public int CopyTo(Span<char> target)
    {
        ObjectDisposedException.ThrowIf(IsEnded, this);
        Asked = Math.Max(Asked, target.Length);
        var length = Math.Min(target.Length, text.Length);
        text.AsSpan(0, length).CopyTo(target);
        return Fails ? throw new InvalidOperationException() : length;
    }
}
