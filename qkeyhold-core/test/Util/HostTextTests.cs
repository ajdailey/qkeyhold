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
    public void Unsafe_characters_go_from_a_text_for_a_window(string text, string expected) =>
        Assert.Equal(expected, HostText.Clean(text, new(100)));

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
}
