using QKeyhold.App.Browse;
using QKeyhold.App.Tests.Databases;
using QKeyhold.App.View;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;

namespace QKeyhold.App.Tests.Browse;

public sealed class EntryTextsTests : IDisposable
{
    private readonly EntryTexts _texts = new(new NoonClock(null));

    public void Dispose() => _texts.Dispose();

    [Theory]
    [InlineData("https://mail.example.com", "mail.example.com")]
    [InlineData("HTTP://mail.example.com:8080/a?b#c", "mail.example.com:8080")]
    [InlineData("https://bank.example@evil.example/", "evil.example")]
    [InlineData("https://evil.example\\@bank.example/", "evil.example")]
    [InlineData("https://a/@bank.example", "a")]
    [InlineData("https://a?@bank.example", "a")]
    [InlineData("https://a#@bank.example", "a")]
    [InlineData("https://", "https://")]
    [InlineData("https://@/", "https://@/")]
    // Browsers skip every slash behind the scheme, and take each of these for one.
    [InlineData("https:///evil.example/login", "evil.example")]
    [InlineData("https:\\\\bank.example@evil.example/", "evil.example")]
    [InlineData("https://[2001:db8::1]:8443/a", "[2001:db8::1]:8443")]
    [InlineData("https://a.example:/b", "a.example:")]
    [InlineData("mail.example.com/inbox", "mail.example.com/inbox")]
    [InlineData("cmd://mock --option", "cmd://mock --option")]
    [InlineData("", "")]
    public void The_table_shows_the_computer_of_a_web_address(string address, string expected)
    {
        var cell = Cell(EntryColumn.Address, address);

        Assert.Equal((expected, null), (cell.Text, cell.Marked));
    }

    /// <summary>A browser would change or refuse these, or finds the computer all the same.</summary>
    [Theory]
    [InlineData("https://bank.example%2fa.evil.example/", "bank.example%2fa.evil.example")]
    [InlineData("https://bank.example evil.example/", "bank.example evil.example")]
    [InlineData("https://bank.example@ev%69l.example/", "ev%69l.example")]
    [InlineData("https://bank.example@evil example/bank.example", "evil example")]
    [InlineData("https://bank.example@<evil.example>/", "<evil.example>")]
    [InlineData("https://bank.example@evil.example:bank.example/", "evil.example:bank.example")]
    [InlineData("https://bank.example@evil.example:000000443/", "evil.example:000000443")]
    [InlineData("https://bank.example@:443/", ":443")]
    [InlineData("https://bank.example@[evil.example]/", "[evil.example]")]
    [InlineData("https://bank.example@[2001:db8::1]evil/", "[2001:db8::1]evil")]
    [InlineData("https://bank.example@[2001:db8::1%25evil]/", "[2001:db8::1%25evil]")]
    [InlineData("https://bank.example@[bad:cafe]/", "[bad:cafe]")]
    [InlineData("https://bank.example@[192.0.2.1]/", "[192.0.2.1]")]
    [InlineData("https:/evil.example", "evil.example")]
    [InlineData("https:/bank.example@evil.example", "evil.example")]
    [InlineData("https:bank.example@evil.example", "evil.example")]
    [InlineData("  https://bank.example@evil.example/", "evil.example")]
    [InlineData("ht\ttps:/\n/bank.example@evil.example/", "evil.example")]
    public void A_computer_that_is_not_clear_shows_with_a_sign(string address, string expected)
    {
        var cell = Cell(EntryColumn.Address, address);

        Assert.Equal((expected, expected, true), (cell.Text, cell.Marked, cell.KeepsEnd));
        // The details say why there is a sign.
        Assert.NotNull(_texts.Address(new MockText(address), isHidden: false).Marked);
    }

    /// <summary>The line of the table can be too short for all of it, and then shows the end.</summary>
    [Theory]
    [InlineData("bank.example@evil.example/bank.example", "bank.example@evil.example")]
    [InlineData("//bank.example@evil.example/", "//bank.example@evil.example")]
    [InlineData("ftp://bank.example@evil.example/", "ftp://bank.example@evil.example")]
    [InlineData("alex@mail.example", "alex@mail.example")]
    public void Without_a_web_address_the_end_of_a_login_stays(string address, string expected)
    {
        var cell = Cell(EntryColumn.Address, address);

        Assert.Equal((expected, null, true), (cell.Text, cell.Marked, cell.KeepsEnd));
    }

    /// <summary>A name before the computer never shows alone, however long it is and whatever follows.</summary>
    [Theory]
    [InlineData("ev%69l.example")]
    [InlineData("evil example")]
    [InlineData("\u0435vil.example")]
    [InlineData("evil.example:bank")]
    [InlineData("")]
    public void A_name_before_an_unusual_computer_does_not_show_alone(string host)
    {
        foreach (var fill in new[] { new string('1', 300), new string(' ', 300), "\u200b", "" })
        {
            foreach (var start in new[] { "https://", "https:", "http:/", "ftp://", "//", "" })
            {
                var address = $"{start}bank.example{fill}@{host}/login";
                var cell = Cell(EntryColumn.Address, address);

                Assert.True(
                    cell.Text == "..."
                        || (cell.KeepsEnd && cell.Text.EndsWith(host, StringComparison.Ordinal)),
                    $"{address}: {cell.Text}"
                );
            }
        }
    }

    /// <summary>The owner of a name is at its end.</summary>
    [Fact]
    public void A_long_computer_shows_its_end()
    {
        var login = string.Concat(Enumerable.Repeat("login.", 100));

        var cell = Cell(EntryColumn.Address, $"https://www.bank.example.{login}evil.example/");
        var codes = Cell(
            EntryColumn.Address,
            $"https://b\u0430nk.{login}\u0435vil.example/"
        ).Marked;

        Assert.StartsWith("...", cell.Text, StringComparison.Ordinal);
        Assert.EndsWith(".login.evil.example", cell.Text, StringComparison.Ordinal);
        Assert.Equal(EntryTexts.RowLength + 3, cell.Text.Length);
        Assert.True(cell.KeepsEnd);
        Assert.StartsWith("...", codes, StringComparison.Ordinal);
        Assert.EndsWith(".login.[U+0435]vil.example", codes, StringComparison.Ordinal);
    }

    /// <summary>The computer stands behind the last @, which can come after any number of characters.</summary>
    [Theory]
    [InlineData(600, "evil.example")]
    [InlineData(8000, "evil.example")]
    [InlineData(9000, "...")]
    public void A_long_name_before_the_computer_does_not_take_its_place(int length, string expected)
    {
        var address = $"https://bank.example:{new string('1', length)}@evil.example/";

        Assert.Equal(expected, Cell(EntryColumn.Address, address).Text);
    }

    /// <summary>A letter of another alphabet looks like the one of a name the user knows.</summary>
    [Fact]
    public void Letters_outside_ascii_in_the_computer_have_a_mark()
    {
        const string address = "https://b\u0430nk.example/\u00e9";

        var cell = Cell(EntryColumn.Address, address);
        var details = _texts.Address(new MockText(address), isHidden: false);

        Assert.Equal("b\u0430nk.example", cell.Text);
        Assert.Equal("b[U+0430]nk.example", cell.Marked);
        Assert.Equal(address, details.Text);
        Assert.Equal("https://b[U+0430]nk.example/[U+00E9]", details.Marked);
        // In the path they are usual.
        Assert.Null(Cell(EntryColumn.Address, "https://bank.example/\u00e9").Marked);
        Assert.Null(
            _texts.Address(new MockText("https://bank.example/\u00e9"), isHidden: false).Marked
        );
    }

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

    public int Length => text.Length;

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
