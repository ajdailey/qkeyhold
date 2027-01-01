using System.Globalization;
using System.Text;

namespace QKeyhold.Core.Util;

/// <summary>How <see cref="HostText.Clean(string, HostTextOptions)"/> treats a text.</summary>
/// <param name="Length">The most UTF-16 units to keep.</param>
/// <param name="Lines">True to keep line ends; a Windows one becomes a plain one.</param>
/// <param name="Replacement">
/// Takes the place of each unsafe character, for a log or a console. Tabs stay together with
/// line ends, and a cut leaves no mark. Null makes a text for a window: unsafe characters go, a tab
/// becomes a blank, blanks at the ends and runs of blank lines go, and <c>...</c> follows a cut.
/// </param>
public readonly record struct HostTextOptions(
    int Length,
    bool Lines = false,
    char? Replacement = null
);

/// <summary>
/// Makes untrusted text safe to show and log. Unsafe are control and format characters, the ones
/// that change text direction among them, line and paragraph separators, unpaired surrogates,
/// U+FFFD, letters and marks that show nothing, and characters without a meaning in Unicode. The
/// joiners U+200C and U+200D, which some scripts and emoji use, are no exception: two names could
/// differ in them alone, and without them a text still reads.
/// </summary>
public static class HostText
{
    /// <summary>Cleans a text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="options">What stays.</param>
    public static string Clean(string text, HostTextOptions options) =>
        Clean(text.AsSpan(), options);

    /// <summary>Cleans a text without a string of the whole.</summary>
    /// <param name="text">The text.</param>
    /// <param name="options">What stays.</param>
    public static string Clean(ReadOnlySpan<char> text, HostTextOptions options) =>
        options.Replacement is { } replacement
            ? Replace(text, options, replacement)
            : Tidy(text, options);

    private static string Replace(
        ReadOnlySpan<char> text,
        HostTextOptions options,
        char replacement
    )
    {
        var clean = new StringBuilder(Math.Min(text.Length, options.Length));
        var safe = options.Lines && text.Contains('\r') ? text.ToString().ReplaceLineEnds() : text;
        foreach (var rune in safe.EnumerateRunes())
        {
            var stays =
                IsSafe(rune, options.Lines) || (options.Lines && rune.Value is '\n' or '\t');
            if (clean.Length + (stays ? rune.Utf16SequenceLength : 1) > options.Length)
            {
                break;
            }
            if (stays)
            {
                clean.Append(rune.ToString());
            }
            else
            {
                clean.Append(replacement);
            }
        }
        return clean.ToString();
    }

    private static string Tidy(ReadOnlySpan<char> text, HostTextOptions options)
    {
        var clean = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value == '\n' && options.Lines)
            {
                TrimBlanks(clean);
                if (clean.Length > 0 && !EndsWithBlankLine(clean))
                {
                    clean.Append('\n');
                }
            }
            else if (rune.Value is '\n' or '\t')
            {
                clean.Append(' ');
            }
            else if (IsSafe(rune, options.Lines))
            {
                clean.Append(rune.ToString());
            }
            if (clean.Length > options.Length)
            {
                clean.Length = char.IsHighSurrogate(clean[options.Length - 1])
                    ? options.Length - 1
                    : options.Length;
                return clean.ToString().Trim() + "...";
            }
        }
        return clean.ToString().Trim();
    }

    /// <summary>
    /// Shows what a window cannot: each unsafe character, and each blank that looks like another one or
    /// stands at an end, becomes its code in place, as in <c>a[U+200B]b</c>. Two texts that differ in such
    /// characters alone differ here.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="length">The most UTF-16 units to keep; <c>...</c> follows a cut.</param>
    /// <param name="lines">Whether line ends, tabs and the forms of characters are nothing to show.</param>
    /// <returns>Null when there is no such character.</returns>
    public static string? Mark(ReadOnlySpan<char> text, int length, bool lines = false)
    {
        var (first, last) = (text.IndexOfAnyExcept(' '), text.LastIndexOfAnyExcept(' '));
        StringBuilder? marked = null;
        var at = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            var isEnd = !lines && rune.Value == ' ' && (first < 0 || at < first || at > last);
            var isLineEnd = lines && text[at..].StartsWith("\r\n");
            if (isEnd || !(isLineEnd || IsPlain(rune, lines)))
            {
                // The characters before it are as they are.
                marked ??= new StringBuilder().Append(text[..Math.Min(at, length + 1)]);
                marked.Append(CultureInfo.InvariantCulture, $"[U+{rune.Value:X4}]");
            }
            else
            {
                marked?.Append(rune.ToString());
            }
            at += rune.Utf16SequenceLength;
            if (marked?.Length > length)
            {
                marked.Length = char.IsHighSurrogate(marked[length - 1]) ? length - 1 : length;
                return marked.Append("...").ToString();
            }
        }
        return marked?.ToString();
    }

    private static bool IsPlain(Rune rune, bool lines) =>
        rune.Value == ' '
        || (lines && rune.Value is '\n' or '\t')
        || (IsSafe(rune, lines) && Rune.GetUnicodeCategory(rune) != UnicodeCategory.SpaceSeparator);

    private static string ReplaceLineEnds(this string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static bool IsSafe(Rune rune, bool lines) =>
        rune != Rune.ReplacementChar
        && !ShowsNothing(rune.Value)
        && (lines || !SelectsForm(rune.Value))
        && Rune.GetUnicodeCategory(rune)
            is not (
                UnicodeCategory.Control
                or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator
                or UnicodeCategory.PrivateUse
                or UnicodeCategory.OtherNotAssigned
            );

    /// <summary>
    /// Finds what looks like a blank or like nothing, though Unicode counts it as a letter, a mark
    /// or a symbol. It could push the rest of a text out of sight.
    /// </summary>
    private static bool ShowsNothing(int character) =>
        character
            is 0x034F // Combining grapheme joiner.
                or 0x115F
                or 0x1160
                or 0x3164
                or 0xFFA0 // Hangul fillers.
                or 0x17B4
                or 0x17B5 // Khmer inherent vowels.
                or 0x2800; // Braille pattern without dots.

    /// <summary>
    /// Finds the characters that choose the form of the one before. Two names could differ in them
    /// alone, so only text of several lines keeps them.
    /// </summary>
    private static bool SelectsForm(int character) =>
        character
            is (>= 0xFE00 and <= 0xFE0F)
                or (>= 0xE0100 and <= 0xE01EF)
                or (>= 0x180B and <= 0x180D)
                or 0x180F; // Mongolian.

    private static void TrimBlanks(StringBuilder text)
    {
        while (text.Length > 0 && text[^1] == ' ')
        {
            text.Length--;
        }
    }

    private static bool EndsWithBlankLine(StringBuilder text) =>
        text.Length > 1 && text[^1] == '\n' && text[^2] == '\n';
}
