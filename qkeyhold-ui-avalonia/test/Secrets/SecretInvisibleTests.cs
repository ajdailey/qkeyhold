using QKeyhold.Ui.Secrets;

namespace QKeyhold.Ui.Tests.Secrets;

/// <summary>Which characters show as a symbol because the user cannot see them.</summary>
public sealed class SecretInvisibleTests
{
    [Theory]
    // Joined to the letter before.
    [InlineData("k\u200Cp", 1)]
    [InlineData("k\u200Dp", 1)]
    [InlineData("k\uFE0Fp", 1)]
    [InlineData("k\uFE0Ep", 1)]
    [InlineData("k\u034Fp", 1)]
    [InlineData("k\u180Bp", 1)]
    [InlineData("k\U000E0041p", 1)]
    [InlineData("k\U000E0100p", 1)]
    [InlineData("k\u200C\u200D\uFE0F", 3)]
    // On their own.
    [InlineData("k\u200B\u202E\u00AD\u2060\uFEFF", 5)]
    [InlineData("\u3164\u115F\u1160\uFFA0\u2800\u00A0\u3000\u2003\u202F", 9)]
    [InlineData("\u2065\uFFF5\U000E0001\U000E0FFF\U0001D173\uFFF9", 6)]
    // Beside an emoji, but not inside one.
    [InlineData("\U0001F468\u200D", 1)]
    [InlineData("\U0001F468\u200Dk", 1)]
    [InlineData("\U0001F468\uFE0F\uFE0F", 1)]
    [InlineData("\U0001F1E9\uFE0F\U0001F1EA", 1)]
    [InlineData("1\uFE0F", 1)]
    [InlineData("\u00B0\uFE0F", 1)]
    [InlineData("\U0001F3F4\U000E0061\U000E0062\U000E007F", 3)]
    [InlineData(
        "\U0001F3F4\U000E0067\U000E0062\U000E0065\U000E006E\U000E0067\U000E007F\U000E0061",
        1
    )]
    // Without a letter that needs it on both sides.
    [InlineData("\u0628\u200C", 1)]
    [InlineData("\u0628\u200Ck", 1)]
    [InlineData("\u0628\u200C\u200C\u0628", 2)]
    [InlineData("\u0661\u200C\u0662", 1)]
    [InlineData("k\u180B\u1820", 1)]
    public void A_character_the_user_cannot_see_is_found(string text, int count)
    {
        Assert.Equal(Enumerable.Repeat(0x25A1, count), Symbols(text));
        Assert.True(SecretInvisible.IsIn(text));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Mock pass-word~")]
    [InlineData("e\u0301\u00E9\u6587\u05D0\u1100\u1161\u0E33")]
    [InlineData("\U0001F468\u200D\U0001F469\u200D\U0001F467")]
    [InlineData(
        "\u2764\uFE0F\u200D\U0001F525\U0001F44D\U0001F3FD\U0001F469\U0001F3FD\u200D\u2695\uFE0F"
    )]
    [InlineData("1\uFE0F\u20E3#\uFE0F\u20E3\U0001F1E9\U0001F1EA")]
    [InlineData("\U0001F3F4\U000E0067\U000E0062\U000E0073\U000E0063\U000E0074\U000E007F")]
    [InlineData("\u0645\u06CC\u200C\u062E\u0648\u0627\u0647\u0645")]
    [InlineData("\u0915\u094D\u200D\u0937\u0915\u094D\u200C\u0937\u0D28\u0D4D\u200D")]
    [InlineData("\u0647\u200D.\u0642 \u0915\u094D\u200C")]
    [InlineData("\u1000\uFE00")]
    [InlineData("\U0001F3F3\uFE0F\u200D\U0001F308\u00A9\uFE0F")]
    [InlineData("\U0001F9D1\U0001F3FD\u200D\U0001F91D\u200D\U0001F9D1\U0001F3FF")]
    [InlineData("\u1820\u180B\u0600\u0661")]
    public void Real_emoji_and_scripts_that_need_a_joiner_show_no_symbol(string text)
    {
        Assert.Empty(Symbols(text));
        Assert.False(SecretInvisible.IsIn(text));
    }

    /// <summary>A box would tell that they are wrong, but the user can have typed them.</summary>
    [Theory]
    // After an emoji that looks the same without it.
    [InlineData("\u2764\uFE0E")]
    [InlineData("\U0001F468\uFE0F")]
    // Between emoji that do not join.
    [InlineData("\U0001F511\u200D\U0001F511")]
    [InlineData("\U0001F468\u200D\U0001F511")]
    [InlineData("\U0001F511\u200D\U0001F469")]
    // Only a few fonts have the other form.
    [InlineData("\u845B\U000E0100")]
    [InlineData("\u98EF\uFE00")]
    // The letter before has no form to change.
    [InlineData("k\u200D\u0628")]
    [InlineData("\u200D\u0628")]
    public void A_part_that_changes_nothing_on_the_screen_is_told_without_a_symbol(string text)
    {
        Assert.Empty(Symbols(text));
        Assert.True(SecretInvisible.IsIn(text));
    }

    [Fact]
    public void Control_characters_and_line_ends_show_as_their_picture()
    {
        Assert.Equal(
            [0x240D, 0x240A, 0x2400, 0x2409, 0x2421, 0x2424, 0x2424, 0x25A1],
            Symbols("a\r\n\0\t\u007F\u0085\u2028\u0090")
        );
        Assert.Empty(Symbols("\uD83Dx\uDD11"));
    }

    private static List<int> Symbols(string text)
    {
        var symbols = new List<int>();
        for (var place = 0; place < text.Length; )
        {
            if (SecretInvisible.Symbol(text, place, out var length) is { } symbol)
            {
                symbols.Add(symbol);
            }
            place += length;
        }
        return symbols;
    }
}
