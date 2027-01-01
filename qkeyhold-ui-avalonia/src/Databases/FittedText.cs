using System.Text;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.TextFormatting.Unicode;

namespace QKeyhold.Ui.Databases;

/// <summary>
/// Makes what a text block can lay out in a short time: the toolkit works on each piece of one font and one
/// script alone. A sign takes the place of a character that no font has, as the toolkit would draw one.
/// </summary>
internal static class FittedText
{
    /// <summary>Ends a text that is cut.</summary>
    internal const string More = "...";

    private const char _missing = '\u25a1';

    /// <summary>The most searches for a text that cannot wait.</summary>
    private const int _mostSearches = 20;

    /// <summary>Makes the start of a text. <see cref="More"/> follows when that is not all.</summary>
    /// <param name="text">The text.</param>
    /// <param name="length">The most characters.</param>
    /// <param name="pieces">The most pieces.</param>
    /// <param name="block">Has the font.</param>
    /// <param name="owner">
    /// Measured again when the search for a font has to wait. With null, characters nobody has searched for get
    /// the sign after some searches.
    /// </param>
    /// <returns>Null when it has to wait.</returns>
    internal static string? Make(
        string text,
        int length,
        int pieces,
        TextBlock block,
        Layoutable? owner
    )
    {
        var (fitted, end) = MakePart(text, length, pieces, block, owner);
        return end < text.Length ? fitted + More : fitted;
    }

    /// <summary>Makes the end of a text. <see cref="More"/> stands before it when that is not all.</summary>
    /// <inheritdoc cref="Make"/>
    internal static string? MakeEnd(
        string text,
        int length,
        int pieces,
        TextBlock block,
        Layoutable? owner
    )
    {
        for (var start = Math.Max(0, text.Length - length); ; )
        {
            if (start > 0 && start < text.Length && char.IsLowSurrogate(text[start]))
            {
                start++;
            }
            var left = text.Length - start;
            var (fitted, end) = MakePart(text[start..], left, pieces, block, owner);
            if (fitted is null)
            {
                return null;
            }
            if (end == left)
            {
                return start == 0 ? fitted : More + fitted;
            }
            // Too many pieces. The half of it can have fewer, and a few characters always do.
            start += (left + 1) / 2;
        }
    }

    /// <summary>Makes the start of a text, and tells where it ends.</summary>
    /// <inheritdoc cref="Make"/>
    /// <returns>
    /// The start, and how many characters of the text it stands for. Null and the whole length when it has to
    /// wait.
    /// </returns>
    internal static (string? Text, int End) MakePart(
        string text,
        int length,
        int pieces,
        TextBlock block,
        Layoutable? owner
    )
    {
        var typeface = new Typeface(
            block.FontFamily,
            block.FontStyle,
            block.FontWeight,
            block.FontStretch
        );
        if (!FontManager.Current.TryGetGlyphTypeface(typeface, out var own))
        {
            var most = text.Length <= length ? text.Length : WholeCharacters(text, length);
            return (text[..most], most);
        }
        StringBuilder? changed = null;
        var (at, searches, last, isMixed) = (0, 0, default(Piece), false);
        foreach (var rune in text.EnumerateRunes())
        {
            if (at + rune.Utf16SequenceLength > length)
            {
                return (changed?.ToString() ?? text[..at], at);
            }
            var face = FontFaces.Own;
            if (!Follows(rune.Value))
            {
                face = FontFaces.Of(rune.Value, own);
                if (face == FontFaces.Unknown)
                {
                    if (owner is not null && !TextTurn.HasTime(owner))
                    {
                        return (null, text.Length);
                    }
                    face =
                        owner is not null || searches++ < _mostSearches
                            ? FontFaces.Search(rune.Value, typeface)
                            : FontFaces.None;
                }
                var isMissing = face == FontFaces.None;
                if (isMissing)
                {
                    face = FontFaces.Own;
                }
                var next = new Piece(face, new Codepoint((uint)rune.Value), ref isMixed, last);
                if (next != last && last != default && --pieces <= 0)
                {
                    return (changed?.ToString() ?? text[..at], at);
                }
                last = next;
                if (isMissing)
                {
                    changed ??= new StringBuilder(text, 0, at, text.Length);
                    changed.Append(_missing);
                }
                else
                {
                    changed?.Append(rune.ToString());
                }
            }
            else
            {
                changed?.Append(rune.ToString());
            }
            at += rune.Utf16SequenceLength;
        }
        return (changed?.ToString() ?? text, text.Length);
    }

    /// <summary>The length without the first half of a character at its end.</summary>
    internal static int WholeCharacters(ReadOnlySpan<char> text, int length) =>
        length > 0 && char.IsHighSurrogate(text[length - 1]) ? length - 1 : length;

    /// <summary>How many pieces a part of a text has at least, before the fonts are known.</summary>
    /// <param name="text">The text.</param>
    /// <param name="pieces">The most pieces.</param>
    /// <returns>The length of the part with that many.</returns>
    internal static int LengthOf(ReadOnlySpan<char> text, int pieces)
    {
        var (at, last, isMixed) = (0, default(Piece), false);
        foreach (var rune in text.EnumerateRunes())
        {
            if (!Follows(rune.Value))
            {
                var next = new Piece(0, new Codepoint((uint)rune.Value), ref isMixed, last);
                if (next != last && last != default && --pieces <= 0)
                {
                    return at;
                }
                last = next;
            }
            at += rune.Utf16SequenceLength;
        }
        return at;
    }

    /// <summary>
    /// Whether a character takes the font of what stands before it: a blank, a line end, and what only chooses
    /// the form of an emoji or letter.
    /// </summary>
    private static bool Follows(int character) =>
        character
            is ' '
                or '\n'
                or (>= 0xFE00 and <= 0xFE0F)
                or (>= 0xE0100 and <= 0xE01EF)
                or (>= 0x180B and <= 0x180F);

    /// <summary>What the characters of a piece have in common.</summary>
    private readonly record struct Piece
    {
        /// <param name="face">The font.</param>
        /// <param name="character">The character.</param>
        /// <param name="isMixed">Set by the first character of a script from right to left.</param>
        /// <param name="last">The piece before, whose script a sign or a digit takes.</param>
        internal Piece(int face, Codepoint character, ref bool isMixed, Piece last)
        {
            var script = character.Script;
            Face = face + 1;
            Script = script is Script.Common or Script.Inherited ? last.Script : script;
            var bidi = character.BiDiClass;
            isMixed |= bidi is BidiClass.RightToLeft or BidiClass.ArabicLetter;
            // Among such characters a number and a sign have a direction of their own.
            Direction = isMixed ? bidi : default;
        }

        private int Face { get; }

        private Script Script { get; }

        private BidiClass Direction { get; }
    }
}
