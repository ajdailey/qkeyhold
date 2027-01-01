using System.Text;
using Avalonia.Media.TextFormatting.Unicode;

namespace QKeyhold.Ui.Databases;

/// <summary>
/// Keeps the order of numbers and signs where a line from right to left is cut: they follow the direction of the
/// letters around them, which are in another part then. A mark that shows nothing takes the place of those.
/// </summary>
internal static class CutDirection
{
    private const string _hebrew = "\u200f";
    private const string _arabic = "\u061c";

    /// <summary>Adds the marks a part needs.</summary>
    /// <param name="text">The whole text.</param>
    /// <param name="start">Where the part starts.</param>
    /// <param name="length">The length of the part.</param>
    /// <param name="shown">What shows of the part.</param>
    internal static string Keep(ReadOnlySpan<char> text, int start, int length, string shown)
    {
        var end = start + length;
        var before = MarkFor(LastLetter(text[..start]));
        var after =
            MarkFor(LastLetter(text[..end])).Length > 0 && GoesOn(text[end..]) ? _hebrew : "";
        return before.Length + after.Length == 0 ? shown : before + shown + after;
    }

    private static string MarkFor(BidiClass letter) =>
        letter switch
        {
            BidiClass.RightToLeft => _hebrew,
            // A number behind it is an Arabic one.
            BidiClass.ArabicLetter => _arabic,
            // From left to right is what a line starts with.
            _ => "",
        };

    /// <summary>The direction of the last letter of a line, or that of a line without one.</summary>
    private static BidiClass LastLetter(ReadOnlySpan<char> text)
    {
        while (!text.IsEmpty && text[^1] != '\n')
        {
            Rune.DecodeLastFromUtf16(text, out var rune, out var length);
            var found = ClassOf(rune);
            if (found is BidiClass.LeftToRight or BidiClass.RightToLeft or BidiClass.ArabicLetter)
            {
                return found;
            }
            text = text[..^length];
        }
        return BidiClass.LeftToRight;
    }

    /// <summary>Whether the next letter or number of a line goes from right to left, as the letter before does.</summary>
    private static bool GoesOn(ReadOnlySpan<char> text)
    {
        while (!text.IsEmpty && text[0] != '\n')
        {
            Rune.DecodeFromUtf16(text, out var rune, out var length);
            switch (ClassOf(rune))
            {
                case BidiClass.LeftToRight:
                    return false;
                case BidiClass.RightToLeft
                or BidiClass.ArabicLetter
                or BidiClass.EuropeanNumber
                or BidiClass.ArabicNumber:
                    return true;
                default:
                    text = text[length..];
                    break;
            }
        }
        return false;
    }

    private static BidiClass ClassOf(Rune rune) => new Codepoint((uint)rune.Value).BiDiClass;
}
