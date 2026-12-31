using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace QKeyhold.Ui.Secrets;

/// <summary>
/// Measures and draws single characters in one font. Each is drawn on its own, so that neither
/// this class nor the renderer holds the text as a whole. It keeps nothing of what it draws.
/// </summary>
internal sealed class SecretGlyphs
{
    /// <summary>Stands for a hidden character.</summary>
    internal const string Mark = "\u2022";

    /// <summary>
    /// The most characters without a font to look for in one measurement. A search takes up to a
    /// millisecond, and a long text of them would hold up the UI.
    /// </summary>
    private const int _mostMisses = 100;

    /// <summary>
    /// The most parts of one character to show; a sign stands for the rest. An emoji has up to 10,
    /// and Unicode's stream-safe format allows 30 marks. A hostile text can have thousands.
    /// </summary>
    private const int _mostParts = 32;

    /// <summary>An ellipsis: the character has more parts.</summary>
    private const int _more = 0x2026;

    /// <summary>Fonts that had a character this one lacks. They are tried before a search.</summary>
    private readonly List<GlyphTypeface> _others = [];

    private readonly SecretBuffer _shaping = new();
    private readonly GlyphInfo[] _single = new GlyphInfo[1];
    private readonly Typeface _typeface;
    private readonly GlyphTypeface _face;
    private readonly double _size;
    private readonly Func<int, GlyphTypeface?> _search;
    private int _misses;

    /// <summary>Loads a font.</summary>
    /// <param name="typeface">The font.</param>
    /// <param name="size">Its size.</param>
    /// <param name="search">
    /// Finds another font that has a character, or null; without it, among the system's fonts.
    /// </param>
    internal SecretGlyphs(Typeface typeface, double size, Func<int, GlyphTypeface?>? search = null)
    {
        _search = search ?? Search;
        _typeface = typeface;
        _size = size;
        _face = FontManager.Current.TryGetGlyphTypeface(typeface, out var face)
            ? face
            : throw new InvalidOperationException("The system has no font");
        var metrics = _face.Metrics;
        var unit = size / metrics.DesignEmHeight;
        Height = metrics.LineSpacing * unit;
        // The distance to the baseline is negative.
        Baseline = (metrics.LineGap * unit / 2) - (metrics.Ascent * unit);
    }

    /// <summary>The height of a line.</summary>
    internal double Height { get; }

    /// <summary>The distance from the top of a line to its baseline.</summary>
    internal double Baseline { get; }

    /// <summary>
    /// Starts the measurement of a text. After <see cref="_mostMisses"/> characters without a font
    /// the rest gets the width of the sign for a missing one; drawing looks for each it shows.
    /// </summary>
    internal void StartMeasuring() => _misses = 0;

    /// <summary>Returns the width of a character.</summary>
    /// <param name="text">The whole text, as its neighbors decide whether the user can see it.</param>
    /// <param name="place">Where the character starts.</param>
    /// <param name="length">Its length, with its marks.</param>
    internal double Width(ReadOnlySpan<char> text, int place, int length) =>
        Show(text, place, length, null, null, default, double.PositiveInfinity);

    /// <summary>Draws a character.</summary>
    /// <param name="context">Where to.</param>
    /// <param name="brush">The color.</param>
    /// <param name="text">The whole text.</param>
    /// <param name="place">Where the character starts.</param>
    /// <param name="length">Its length, with its marks.</param>
    /// <param name="at">The left end of its baseline.</param>
    /// <param name="right">Where the visible part ends.</param>
    internal void Draw(
        DrawingContext context,
        IBrush brush,
        ReadOnlySpan<char> text,
        int place,
        int length,
        Point at,
        double right
    ) => Show(text, place, length, context, brush, at, right);

    /// <summary>A symbol follows the character for each part of it that the user cannot see.</summary>
    private double Show(
        ReadOnlySpan<char> text,
        int place,
        int length,
        DrawingContext? context,
        IBrush? brush,
        Point at,
        double right
    )
    {
        var last = place + length;
        _ = Rune.DecodeFromUtf16(text[place..last], out var rune, out var used);
        if (used == length)
        {
            var shown = SecretInvisible.Symbol(text, place, out _) ?? rune.Value;
            return Single(shown, context, brush, at);
        }
        var end = place;
        for (var parts = 0; parts < _mostParts && end < last; parts++)
        {
            _ = Rune.DecodeFromUtf16(text[end..last], out _, out used);
            end += used;
        }
        var width = Shape(text, place, end, context, brush, at);
        for (; place < end && at.X + width <= right; place += used)
        {
            if (SecretInvisible.Symbol(text, place, out used) is { } symbol)
            {
                width += Single(symbol, context, brush, at + new Point(width, 0));
            }
        }
        return end < last ? width + Single(_more, context, brush, at + new Point(width, 0)) : width;
    }

    private double Single(int character, DrawingContext? context, IBrush? brush, Point at)
    {
        var (face, glyph) = Find(character, search: context is not null || _misses < _mostMisses);
        var width = face.TryGetHorizontalGlyphAdvance(glyph, out var advance)
            ? advance * _size / face.Metrics.DesignEmHeight
            : _size / 2;
        if (context is not null)
        {
            _single[0] = new GlyphInfo(glyph, 0, width);
            Draw(context, brush, face, _single, at);
            _single[0] = default;
        }
        return width;
    }

    private (GlyphTypeface Face, ushort Glyph) Find(int character, bool search)
    {
        if (_face.CharacterToGlyphMap.TryGetGlyph(character, out var glyph))
        {
            return (_face, glyph);
        }
        foreach (var face in _others)
        {
            if (face.CharacterToGlyphMap.TryGetGlyph(character, out glyph))
            {
                return (face, glyph);
            }
        }
        if (search && _search(character) is { } other)
        {
            _others.Add(other);
            return (other, other.CharacterToGlyphMap.GetGlyph(character));
        }
        _misses++;
        // Glyph 0 is the font's box for a missing character.
        return (_face, 0);
    }

    private GlyphTypeface? Search(int character) =>
        FontManager.Current.TryMatchCharacter(
            character,
            _typeface.Style,
            _typeface.Weight,
            _typeface.Stretch,
            _typeface.FontFamily,
            CultureInfo.CurrentCulture,
            out var match
        )
        && FontManager.Current.TryGetGlyphTypeface(match, out var face)
        && face.CharacterToGlyphMap.ContainsGlyph(character)
            ? face
            : null;

    /// <summary>Places the marks of a character, or joins its code points.</summary>
    private double Shape(
        ReadOnlySpan<char> text,
        int place,
        int end,
        DrawingContext? context,
        IBrush? brush,
        Point at
    )
    {
        try
        {
            // The shaper looks at the whole array around its text, so it gets one of its own.
            for (var used = 0; place < end; place += used)
            {
                if (SecretInvisible.Symbol(text, place, out used) is null)
                {
                    _shaping.Replace(_shaping.Length, 0, text.Slice(place, used));
                }
            }
            if (_shaping.Length == 0)
            {
                return 0;
            }
            _ = Rune.DecodeFromUtf16(_shaping.Span, out var first, out var only);
            if (only == _shaping.Length)
            {
                return Single(first.Value, context, brush, at);
            }
            var face = Find(first.Value, search: context is not null || _misses < _mostMisses).Face;
            using var glyphs = TextShaper.Current.ShapeText(
                _shaping.Memory,
                new TextShaperOptions(face, _size)
            );
            var width = 0.0;
            foreach (var glyph in glyphs)
            {
                width += glyph.GlyphAdvance;
            }
            if (context is not null)
            {
                Draw(context, brush, face, glyphs, at);
            }
            // Its arrays go back to a pool, which does not clear them.
            for (var index = 0; index < glyphs.Length; index++)
            {
                glyphs[index] = default;
            }
            return width;
        }
        finally
        {
            _shaping.Clear();
        }
    }

    private void Draw(
        DrawingContext context,
        IBrush? brush,
        GlyphTypeface face,
        IReadOnlyList<GlyphInfo> glyphs,
        Point at
    )
    {
        // Without its characters, which only a layout needs.
        using var run = new GlyphRun(face, _size, default, glyphs, at);
        context.DrawGlyphRun(brush, run);
    }
}
