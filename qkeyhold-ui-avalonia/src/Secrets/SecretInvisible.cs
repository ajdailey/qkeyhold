using System.Buffers;
using System.Globalization;
using System.Text;

namespace QKeyhold.Ui.Secrets;

/// <summary>
/// Finds characters the user cannot see, such as a zero-width space from a web page. A joiner or
/// selector inside an emoji, or between letters of a script that needs it, is not one of them.
/// </summary>
internal static class SecretInvisible
{
    private const int _pictures = 0x2400;
    private const int _pictureOfDelete = 0x2421;
    private const int _pictureOfLineEnd = 0x2424;
    private const int _box = 0x25A1;
    private const int _nonJoiner = 0x200C;
    private const int _joiner = 0x200D;
    private const int _textSelector = 0xFE0E;
    private const int _emojiSelector = 0xFE0F;
    private const int _keycap = 0x20E3;

    /// <summary>
    /// Unicode's Default_Ignorable_Code_Point where the category does not tell, the Hangul fillers
    /// and the empty Braille pattern.
    /// </summary>
    private static readonly (int First, int Last)[] _ignorable =
    [
        (0x034F, 0x034F),
        (0x115F, 0x1160),
        (0x17B4, 0x17B5),
        (0x180B, 0x180F),
        (0x2065, 0x2065),
        (0x2800, 0x2800),
        (0x3164, 0x3164),
        (0xFE00, 0xFE0F),
        (0xFFA0, 0xFFA0),
        (0xFFF0, 0xFFF8),
        (0xE0000, 0xE0FFF),
    ];

    /// <summary>Signs around Arabic, Syriac and Kaithi numbers: format characters with a picture.</summary>
    private static readonly (int First, int Last)[] _seenFormat =
    [
        (0x0600, 0x0605),
        (0x06DD, 0x06DD),
        (0x070F, 0x070F),
        (0x0890, 0x0891),
        (0x08E2, 0x08E2),
        (0x110BD, 0x110BD),
        (0x110CD, 0x110CD),
    ];

    private static readonly (int First, int Last)[] _emoji =
    [
        (0x00A9, 0x00A9),
        (0x00AE, 0x00AE),
        (0x203C, 0x203C),
        (0x2049, 0x2049),
        (0x2122, 0x2122),
        (0x2139, 0x2139),
        (0x2194, 0x21AA),
        (0x231A, 0x23FF),
        (0x24C2, 0x24C2),
        (0x25AA, 0x25FE),
        (0x2600, 0x27BF),
        (0x2934, 0x2935),
        (0x2B05, 0x2B55),
        (0x3030, 0x3030),
        (0x303D, 0x303D),
        (0x3297, 0x3299),
        (0x1F000, 0x1F1E5),
        (0x1F200, 0x1FAFF),
    ];

    /// <summary>
    /// Arabic, Syriac, N'Ko, Mandaic, the Indic scripts, Myanmar, Khmer and Mongolian, whose
    /// letters change their form with a joiner.
    /// </summary>
    private static readonly (int First, int Last)[] _joining =
    [
        (0x0600, 0x077F),
        (0x07C0, 0x07FF),
        (0x0840, 0x085F),
        (0x08A0, 0x0DFF),
        (0x1000, 0x109F),
        (0x1780, 0x18AF),
    ];

    /// <summary>Myanmar and Phags-pa letters and Han characters, which have variants.</summary>
    private static readonly (int First, int Last)[] _varying =
    [
        (0x1000, 0x109F),
        (0xA840, 0xA871),
        (0x3400, 0x4DBF),
        (0x4E00, 0x9FFF),
        (0xAA60, 0xAA7F),
        (0xF900, 0xFAFF),
        (0x20000, 0x3FFFD),
    ];

    private static readonly SearchValues<char> _viramas = SearchValues.Create(
        "\u094D\u09CD\u0A4D\u0ACD\u0B4D\u0BCD\u0C4D\u0CCD\u0D4D\u0DCA\u1039\u17D2"
    );

    /// <summary>England, Scotland and Wales: the only flags written with tag characters.</summary>
    private static readonly string[] _flags =
    [
        "\U0001F3F4\U000E0067\U000E0062\U000E0065\U000E006E\U000E0067\U000E007F",
        "\U0001F3F4\U000E0067\U000E0062\U000E0073\U000E0063\U000E0074\U000E007F",
        "\U0001F3F4\U000E0067\U000E0062\U000E0077\U000E006C\U000E0073\U000E007F",
    ];

    /// <summary>
    /// Returns true when a text has a character the user cannot see, also one that gets no symbol.
    /// </summary>
    /// <param name="text">The text.</param>
    internal static bool IsIn(ReadOnlySpan<char> text)
    {
        for (var place = 0; place < text.Length; )
        {
            if (Symbol(text, place, out var length) is not null || IsSilent(text, place))
            {
                return true;
            }
            place += length;
        }
        return false;
    }

    /// <summary>Returns the code point to show for one the user cannot see, or null.</summary>
    /// <param name="text">The whole text.</param>
    /// <param name="place">Where the code point starts.</param>
    /// <param name="length">Its length.</param>
    internal static int? Symbol(ReadOnlySpan<char> text, int place, out int length)
    {
        if (Rune.DecodeFromUtf16(text[place..], out var rune, out length) != OperationStatus.Done)
        {
            // Half a character shows as the replacement character.
            return null;
        }
        return rune.Value switch
        {
            < 0x20 => _pictures + rune.Value,
            0x7F => _pictureOfDelete,
            0x85 or 0x2028 or 0x2029 => _pictureOfLineEnd,
            >= ' ' and < 0x7F => null,
            _ => IsBlank(rune) && !Belongs(text, place, rune.Value, length) ? _box : null,
        };
    }

    private static bool IsBlank(Rune rune) =>
        Rune.GetUnicodeCategory(rune) switch
        {
            UnicodeCategory.Control or UnicodeCategory.SpaceSeparator => true,
            UnicodeCategory.Format => !In(_seenFormat, rune.Value),
            _ => In(_ignorable, rune.Value),
        };

    private static bool Belongs(ReadOnlySpan<char> text, int place, int value, int length)
    {
        _ = Rune.DecodeLastFromUtf16(text[..place], out var before, out _);
        _ = Rune.DecodeFromUtf16(text[(place + length)..], out var after, out _);
        return value switch
        {
            // At the end of a word it keeps the form a letter has inside one.
            _joiner => IsJoiningLetter(before)
                || IsJoiningLetter(after)
                || (
                    (In(_emoji, before.Value) || before.Value == _emojiSelector)
                    && In(_emoji, after.Value)
                ),
            _nonJoiner => (IsJoiningLetter(before) && IsJoiningLetter(after))
                || (before.IsBmp && _viramas.Contains((char)before.Value)),
            _textSelector => In(_emoji, before.Value),
            _emojiSelector => In(_emoji, before.Value)
                || (before.Value is '#' or '*' or (>= '0' and <= '9') && after.Value == _keycap),
            // Selects one of the forms of a Mongolian letter.
            (>= 0x180B and <= 0x180D) or 0x180F => before.Value is >= 0x1820 and <= 0x18AA,
            // Selects one of the forms of a Han, Myanmar or Phags-pa letter.
            (>= 0xFE00 and <= 0xFE02) or (>= 0xE0100 and <= 0xE01EF) => In(_varying, before.Value),
            >= 0xE0020 and <= 0xE007F => IsInFlag(text, place),
            _ => false,
        };
    }

    /// <summary>
    /// True for a joiner or selector that <see cref="Belongs"/> lets pass although the text looks
    /// the same without it.
    /// </summary>
    private static bool IsSilent(ReadOnlySpan<char> text, int place)
    {
        if (text[place] < _nonJoiner)
        {
            return false;
        }
        _ = Rune.DecodeFromUtf16(text[place..], out var rune, out var length);
        var rest = text[..place];
        _ = Rune.DecodeLastFromUtf16(rest, out var before, out var used);
        return rune.Value switch
        {
            _joiner => !IsJoiningLetter(before)
                && !SecretEmoji.Joins(BeforeSelector(rest, before, used), text[(place + length)..]),
            // No emoji of Unicode's list has it, and the fonts here draw the same picture.
            _textSelector => true,
            _emojiSelector => before.Value > 0x7F && !SecretEmoji.IsTextByDefault(before),
            // Few fonts have another form of a Han character.
            (>= 0xFE00 and <= 0xFE02) or (>= 0xE0100 and <= 0xE01EF) => !IsMyanmarOrPhagsPa(before),
            _ => false,
        };
    }

    private static Rune BeforeSelector(ReadOnlySpan<char> text, Rune last, int length)
    {
        if (last.Value == _emojiSelector)
        {
            _ = Rune.DecodeLastFromUtf16(text[..^length], out last, out _);
        }
        return last;
    }

    private static bool IsMyanmarOrPhagsPa(Rune rune) =>
        rune.Value
            is (>= 0x1000 and <= 0x109F)
                or (>= 0xA840 and <= 0xA871)
                or (>= 0xAA60 and <= 0xAA7F);

    private static bool IsJoiningLetter(Rune rune) =>
        In(_joining, rune.Value)
        && Rune.GetUnicodeCategory(rune)
            is UnicodeCategory.OtherLetter
                or UnicodeCategory.ModifierLetter
                or UnicodeCategory.NonSpacingMark
                or UnicodeCategory.SpacingCombiningMark;

    /// <summary>Looks back no further than a flag is long, as a text can be long.</summary>
    private static bool IsInFlag(ReadOnlySpan<char> text, int place)
    {
        foreach (var flag in _flags)
        {
            var from = Math.Max(0, place + 2 - flag.Length);
            var start = text[from..place].LastIndexOf(flag.AsSpan(0, 2));
            if (start >= 0 && text[(from + start)..].StartsWith(flag, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static bool In((int First, int Last)[] ranges, int value)
    {
        foreach (var (first, last) in ranges)
        {
            if (value >= first && value <= last)
            {
                return true;
            }
        }
        return false;
    }
}
