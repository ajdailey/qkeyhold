using System.Buffers;
using System.Globalization;
using System.Text;

namespace QKeyhold.Ui.Secrets;

/// <summary>
/// Finds characters as the user sees them, with their marks, and words, without a copy of the
/// text.
/// </summary>
internal static class SecretCharacters
{
    private enum Kind
    {
        Space,
        Word,
        Sign,
    }

    /// <summary>Returns the length of the first character; 0 for an empty text.</summary>
    /// <param name="text">The text.</param>
    internal static int Length(ReadOnlySpan<char> text) =>
        StringInfo.GetNextTextElementLength(text);

    /// <summary>Returns the end of the character that starts before a place, or 0.</summary>
    /// <param name="text">The text.</param>
    /// <param name="place">The place; one inside a character moves to its end.</param>
    internal static int Snap(ReadOnlySpan<char> text, int place)
    {
        var end = 0;
        while (end < place)
        {
            end += Length(text[end..]);
        }
        return end;
    }

    /// <summary>Returns the start of the character before a place.</summary>
    /// <param name="text">The text.</param>
    /// <param name="place">The place.</param>
    internal static int Before(ReadOnlySpan<char> text, int place)
    {
        var start = 0;
        for (var next = 0; next < place; next += Length(text[next..]))
        {
            start = next;
        }
        return start;
    }

    /// <summary>Returns the end of the character after a place.</summary>
    /// <param name="text">The text.</param>
    /// <param name="place">The place, between two characters.</param>
    internal static int After(ReadOnlySpan<char> text, int place) => place + Length(text[place..]);

    /// <summary>Returns the start of the word before a place.</summary>
    /// <param name="text">The text.</param>
    /// <param name="place">The place.</param>
    internal static int WordBefore(ReadOnlySpan<char> text, int place)
    {
        var start = 0;
        var last = Kind.Space;
        for (var next = 0; next < place; next += Length(text[next..]))
        {
            var kind = KindOf(text[next..]);
            if (kind != last && kind != Kind.Space)
            {
                start = next;
            }
            last = kind;
        }
        return start;
    }

    /// <summary>Returns the start of the word after a place, or the end of the text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="place">The place, between two characters.</param>
    internal static int WordAfter(ReadOnlySpan<char> text, int place)
    {
        var last = place < text.Length ? KindOf(text[place..]) : Kind.Space;
        while (place < text.Length)
        {
            place = After(text, place);
            var kind = place < text.Length ? KindOf(text[place..]) : last;
            if (kind != last && kind != Kind.Space)
            {
                break;
            }
            last = kind;
        }
        return place;
    }

    /// <summary>Returns the word, or the run of spaces or signs, at a place.</summary>
    /// <param name="text">The text.</param>
    /// <param name="place">The place; at the end of the text the last word counts.</param>
    internal static (int Start, int End) WordAt(ReadOnlySpan<char> text, int place)
    {
        var (start, end) = (0, 0);
        var last = Kind.Space;
        while (end < text.Length)
        {
            var kind = KindOf(text[end..]);
            if (kind != last)
            {
                if (end > place)
                {
                    break;
                }
                (start, last) = (end, kind);
            }
            end = After(text, end);
        }
        return (start, end);
    }

    private static Kind KindOf(ReadOnlySpan<char> text)
    {
        if (Rune.DecodeFromUtf16(text, out var rune, out _) != OperationStatus.Done)
        {
            return Kind.Sign;
        }
        return Rune.IsWhiteSpace(rune) ? Kind.Space
            : Rune.IsLetterOrDigit(rune) || rune.Value == '_' ? Kind.Word
            : Kind.Sign;
    }
}
