using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace QKeyhold.Ui.Secrets;

/// <summary>
/// Where the characters of a text stand. Their widths tell something about a shown text, so they
/// are kept and cleared as the text is.
/// </summary>
internal sealed class SecretLayout
{
    private const int _smallest = 64;

    private Stop[] _stops = [];

    /// <summary>The array before the last change, all zero.</summary>
    private Stop[] _spare = [];

    /// <summary>Clears a layout whose owner forgot it.</summary>
    ~SecretLayout() => Clear();

    /// <summary>The number of characters.</summary>
    internal int Count { get; private set; }

    /// <summary>The width of the text.</summary>
    internal double Width => Count == 0 ? 0 : _stops[Count].Left;

    /// <summary>Measures a text. Characters away from a change keep their widths.</summary>
    /// <param name="text">The text.</param>
    /// <param name="glyphs">The font.</param>
    /// <param name="shown">False when each character is a mark.</param>
    /// <param name="kept">
    /// How many units at the start and at the end are as they were in the last call with the same
    /// font and the same <paramref name="shown"/>; 0 measures all.
    /// </param>
    /// <returns>How many characters it measured.</returns>
    internal int Measure(
        ReadOnlySpan<char> text,
        SecretGlyphs glyphs,
        bool shown,
        (int Start, int End) kept
    )
    {
        glyphs.StartMeasuring();
        var (old, count) = (_stops, Count);
        _stops = Take(text.Length + 1);
        Count = 0;
        // The last character that is kept can join with what follows, so it is measured again.
        while (Count + 1 < count && old[Count + 2].Place <= kept.Start)
        {
            _stops[Count] = old[Count];
            Count++;
        }
        var (place, left) = Count == 0 ? (0, 0.0) : (old[Count].Place, old[Count].Left);
        var mark = shown ? 0 : glyphs.Width(SecretGlyphs.Mark, 0, SecretGlyphs.Mark.Length);
        var moved = text.Length - (count == 0 ? 0 : old[count].Place);
        var next = Count;
        var behind = false;
        var measured = 0;
        while (place < text.Length)
        {
            if (text.Length - place <= kept.End)
            {
                while (next < count && old[next].Place + moved < place)
                {
                    next++;
                }
                // The first character behind the change is measured, as it can join with it.
                if (behind && next < count && old[next].Place + moved == place)
                {
                    var wider = left - old[next].Left;
                    for (; next < count; next++)
                    {
                        _stops[Count++] = new(old[next].Place + moved, old[next].Left + wider);
                    }
                    (place, left) = (text.Length, old[count].Left + wider);
                    break;
                }
                behind = true;
            }
            _stops[Count++] = new Stop(place, left);
            var length = SecretCharacters.Length(text[place..]);
            measured++;
            left += shown ? glyphs.Width(text, place, length) : mark;
            place += length;
        }
        _stops[Count] = new Stop(place, left);
        Zero(old);
        _spare = old;
        return measured;
    }

    /// <summary>Returns the start and the left edge of a character, or of the end of the text.</summary>
    /// <param name="character">Its number, from 0 to <see cref="Count"/>.</param>
    internal (int Place, double Left) this[int character] =>
        Count == 0 ? (0, 0) : (_stops[character].Place, _stops[character].Left);

    /// <summary>Returns the left edge of a place between two characters.</summary>
    /// <param name="place">The place in the text.</param>
    internal double Left(int place)
    {
        var character = 0;
        while (character < Count && _stops[character].Place < place)
        {
            character++;
        }
        return this[character].Left;
    }

    /// <summary>Returns the place between two characters that is nearest to a distance.</summary>
    /// <param name="distance">The distance from the start of the text.</param>
    internal int Nearest(double distance)
    {
        var character = 0;
        while (
            character < Count
            && (_stops[character].Left + _stops[character + 1].Left) / 2 < distance
        )
        {
            character++;
        }
        return this[character].Place;
    }

    /// <summary>Forgets the text.</summary>
    internal void Clear()
    {
        Zero(_stops);
        Count = 0;
    }

    private Stop[] Take(int length) =>
        _spare.Length >= length
            ? _spare
            : GC.AllocateArray<Stop>(Math.Max(_smallest, checked(length * 2)), pinned: true);

    private static void Zero(Stop[] stops) =>
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(stops.AsSpan()));

    private readonly record struct Stop(int Place, double Left);
}
