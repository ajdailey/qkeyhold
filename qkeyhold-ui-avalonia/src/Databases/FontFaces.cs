using System.Globalization;
using Avalonia.Media;
using QKeyhold.Ui.Secrets;

namespace QKeyhold.Ui.Databases;

/// <summary>
/// Remembers in which font of the system each character is that the font of the program lacks. The toolkit
/// searches again each time, up to a millisecond for a character that no font has. What it remembers are
/// single characters, without order or count. For the UI thread.
/// </summary>
internal static class FontFaces
{
    /// <summary>The font of the program.</summary>
    internal const int Own = 0;

    /// <summary>No font has the character.</summary>
    internal const int None = 1;

    /// <summary>Not searched yet.</summary>
    internal const int Unknown = -1;

    private const int _pageBits = 8;

    /// <summary>The number of the font for each character, 0 for one that was not searched.</summary>
    private static readonly byte[]?[] _pages = new byte[0x110000 >> _pageBits][];

    private static readonly List<string> _names = [];

    /// <summary>Returns the number of the font for a character.</summary>
    /// <param name="character">The code point.</param>
    /// <param name="own">The font of the program.</param>
    internal static int Of(int character, GlyphTypeface own) =>
        own.CharacterToGlyphMap.ContainsGlyph(character) ? Own
        : _pages[character >> _pageBits]?[character & 0xFF] is { } known and not 0 ? known
        : Unknown;

    /// <summary>Searches the fonts of the system for a character.</summary>
    /// <param name="character">The code point.</param>
    /// <param name="typeface">The font of the program.</param>
    internal static int Search(int character, Typeface typeface)
    {
        var found =
            FontManager.Current.TryMatchCharacter(
                character,
                typeface.Style,
                typeface.Weight,
                typeface.Stretch,
                typeface.FontFamily,
                CultureInfo.CurrentCulture,
                out var match
            )
            && FontManager.Current.TryGetGlyphTypeface(match, out var face)
            && !SecretFonts.IsLastResort(face.FamilyName)
            && face.CharacterToGlyphMap.ContainsGlyph(character)
                ? NumberOf(match.FontFamily.Name)
                : None;
        (_pages[character >> _pageBits] ??= new byte[1 << _pageBits])[character & 0xFF] =
            (byte)found;
        return found;
    }

    /// <summary>The fonts past the last number share it.</summary>
    private static int NumberOf(string name)
    {
        var index = _names.IndexOf(name);
        if (index < 0)
        {
            index = _names.Count;
            _names.Add(name);
        }
        return Math.Min(index + None + 1, byte.MaxValue);
    }
}
