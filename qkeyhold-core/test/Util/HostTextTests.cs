using System.Globalization;
using System.Text;
using QKeyhold.Core.Util;

namespace QKeyhold.Core.Tests.Util;

public sealed class HostTextTests
{
    [Theory]
    [InlineData("a\u001b[31mb\u0007", "a[31mb")]
    [InlineData("user\u202egnp.exe", "usergnp.exe")]
    [InlineData("\u2066x\u2069\u200f\u200b", "x")]
    [InlineData("a\ud800b", "ab")]
    [InlineData("one\r\ntwo\tthree", "one two three")]
    [InlineData("\u6587\u5b57", "\u6587\u5b57")]
    [InlineData("a\u3164\u2800\u115f\u1160\uffa0\u034f\u17b4\u17b5b", "ab")]
    [InlineData("a\ufe00\ufe0f\U000e0100\U000e01ef\u180b\u180d\u180fb", "ab")]
    public void Unsafe_characters_go_from_a_text_for_a_window(string text, string expected) =>
        Assert.Equal(expected, HostText.Clean(text, new(100)));

    /// <summary>
    /// None stays, those that join letters or emoji included: a text loses its look at most, and two
    /// names that differ cannot look the same.
    /// </summary>
    [Fact]
    public void No_format_character_stays()
    {
        var found = new HashSet<int>();
        for (var i = 0; i <= 0x10FFFF; i++)
        {
            if (
                Rune.TryCreate(i, out var rune)
                && Rune.GetUnicodeCategory(rune) == UnicodeCategory.Format
            )
            {
                found.Add(i);
                Assert.Equal("ab", HostText.Clean($"a{rune}b", new(100)));
                Assert.Equal("a_b", HostText.Clean($"a{rune}b", new(100, Replacement: '_')));
            }
        }
        // So that an older table of the system does not make this test say nothing.
        int[] known = [0xAD, 0x61C, 0x200B, 0x200C, 0x200D, 0x2060, 0x2064, 0xFEFF, 0xFFF9, 0xFFFB];
        Assert.Subset(found, known.ToHashSet());
    }

    [Fact]
    public void Lines_stay_on_request_without_runs_of_blank_ones() =>
        Assert.Equal("a\n\nb", HostText.Clean("\n\na  \r\n\n\n\n\nb\n", new(100, Lines: true)));

    [Fact]
    public void A_long_text_is_cut_between_characters_and_marked()
    {
        Assert.Equal("abc...", HostText.Clean("abcdef", new(3)));
        Assert.Equal("ab...", HostText.Clean("ab\U0001F600cd", new(3)));
    }

    /// <summary>What the log needs: nothing goes without a trace.</summary>
    [Theory]
    [InlineData("a\tb\r\nc", true, "a\tb\nc")]
    [InlineData("a\rb\r\r\n", true, "a_b_\n")]
    [InlineData("a\tb\r\nc", false, "a_b__c")]
    [InlineData("\u001b[2J\u009b\u0085\u2028\u2029", true, "_[2J____")]
    [InlineData("\u202eevil\u202c\u2066\u200e\u061c", true, "_evil____")]
    [InlineData("\udb40\udc41 \U0001F600", true, "_ \U0001F600")]
    [InlineData("  a  ", false, "  a  ")]
    [InlineData("\u2764\ufe0f\U000e0100", false, "\u2764__")]
    [InlineData("\u2764\ufe0f\U000e0100", true, "\u2764\ufe0f\U000e0100")]
    public void A_replacement_takes_the_place_of_each_unsafe_character(
        string text,
        bool lines,
        string expected
    ) => Assert.Equal(expected, HostText.Clean(text, new(100, lines, '_')));

    /// <summary>Built here, because an attribute stores UTF-8, which has no half pairs.</summary>
    [Fact]
    public void Half_a_surrogate_pair_is_replaced() =>
        Assert.Equal("a_b_", HostText.Clean("a" + '\ud83d' + "b" + '\ude00', new(9, false, '_')));

    [Fact]
    public void A_text_with_replacements_is_cut_between_characters_without_a_mark()
    {
        Assert.Equal("ab", HostText.Clean("ab\U0001F600", new(3, Replacement: '_')));
        Assert.Equal("ab\U0001F600", HostText.Clean("ab\U0001F600c", new(4, Replacement: '_')));
        Assert.Equal("", HostText.Clean("abc", new(0, Replacement: '_')));
    }

    [Theory]
    [InlineData("a b", false, null)]
    [InlineData("", false, null)]
    [InlineData("a\u200bb", false, "a[U+200B]b")]
    [InlineData(" a b  ", false, "[U+0020]a b[U+0020][U+0020]")]
    [InlineData("  ", false, "[U+0020][U+0020]")]
    [InlineData("a\u00a0b\u3000c", false, "a[U+00A0]b[U+3000]c")]
    [InlineData("a\tb\r\nc", false, "a[U+0009]b[U+000D][U+000A]c")]
    [InlineData("\U0001F600\u202e\U0001F600", false, "\U0001F600[U+202E]\U0001F600")]
    [InlineData("\udb40\udc41", false, "[U+E0041]")]
    [InlineData("\u2764\ufe0f", false, "\u2764[U+FE0F]")]
    [InlineData("\u2764\ufe0f", true, null)]
    [InlineData(" a\tb\r\nc\n ", true, null)]
    [InlineData("a\rb\r\nc", true, "a[U+000D]b\r\nc")]
    [InlineData("a\u200db", true, "a[U+200D]b")]
    public void A_mark_shows_each_character_that_cannot_be_seen(
        string text,
        bool lines,
        string? expected
    ) => Assert.Equal(expected, HostText.Mark(text, 100, lines));

    [Theory]
    [InlineData("abc\u200bdef", 5, "abc[U...")]
    [InlineData("\u200babc", 9, "[U+200B]a...")]
    [InlineData("\u200babc", 11, "[U+200B]abc")]
    [InlineData("\u200b\U0001F600", 9, "[U+200B]...")]
    [InlineData("abcdefghi\u200b", 3, "abc...")]
    public void A_mark_is_cut_between_characters(string text, int length, string expected) =>
        Assert.Equal(expected, HostText.Mark(text, length));

    /// <summary>Whatever a window leaves out has a mark, or two texts would look the same.</summary>
    [Fact]
    public void Every_character_that_a_window_leaves_out_has_a_mark()
    {
        for (var value = 0; value <= 0x10FFFF; value++)
        {
            if (!Rune.IsValid(value))
            {
                continue;
            }
            var text = $"a{new Rune(value)}b";
            if (HostText.Clean(text, new(100)) != text)
            {
                Assert.Equal($"a[U+{value:X4}]b", HostText.Mark(text, 100));
            }
        }
    }
}
