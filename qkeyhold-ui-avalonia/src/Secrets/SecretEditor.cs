using System.Buffers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using QKeyhold.Core.Security;

namespace QKeyhold.Ui.Secrets;

/// <summary>
/// The text of a <see cref="SecretField"/>, its caret and its selection, which never stand inside
/// a character.
/// </summary>
internal sealed class SecretEditor
{
    /// <summary>Line feed, vertical tab, form feed, carriage return, next line, separators.</summary>
    private const string _lineEnds = "\n\v\f\r\u0085\u2028\u2029";

    private static readonly SearchValues<char> _searched = SearchValues.Create(_lineEnds);

    private readonly SecretBuffer _buffer = new();

    /// <summary>The most a loaded text can have, in UTF-16 units.</summary>
    internal const int LargestLoaded = 65_536;

    /// <summary>The place after a typed first half, while it waits for the second; else 0.</summary>
    private int _half;

    /// <summary>The first units of the text that are the same since the last report.</summary>
    private int _keptStart;

    /// <summary>The last units of the text that are the same since the last report.</summary>
    private int _keptEnd;

    /// <summary>
    /// The largest length in UTF-16 units of what the user enters. A longer text that is there
    /// stays.
    /// </summary>
    internal int LargestLength { get; set; } = 4096;

    /// <summary>True when the whole text counts as one word, so that no key shows where one ends.</summary>
    internal bool IsOneWord { get; set; } = true;

    /// <summary>The text as it is drawn, until the next change. A half that waits is part of it.</summary>
    internal ReadOnlySpan<char> Text => _buffer.Span;

    /// <summary>True without a text, or with nothing but a half that waits.</summary>
    internal bool IsEmpty => _buffer.Length == (_half > 0 ? 1 : 0);

    /// <summary>Grows with each change of the text.</summary>
    internal int Version { get; private set; }

    /// <summary>The caret.</summary>
    internal int Caret { get; private set; }

    /// <summary>The end of the selection away from the caret.</summary>
    internal int Anchor { get; private set; }

    /// <summary>The start of the selection.</summary>
    internal int Start => Math.Min(Caret, Anchor);

    /// <summary>The end of the selection.</summary>
    internal int End => Math.Max(Caret, Anchor);

    /// <summary>
    /// Puts a pasted text in place of the selection. Line ends after the text are left out, as a
    /// copied line brings one; a text with others, a control character or half a character is
    /// refused.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>Why it was refused, or null.</returns>
    internal SecretRefusal? Insert(ReadOnlySpan<char> text)
    {
        text = text.TrimEnd(_lineEnds);
        if (text.IsEmpty)
        {
            return null;
        }
        if (text.ContainsAny(_searched))
        {
            return SecretRefusal.SeveralLines;
        }
        for (var place = 0; place < text.Length; )
        {
            var state = Rune.DecodeFromUtf16(text[place..], out var rune, out var length);
            if (state != OperationStatus.Done || Rune.IsControl(rune))
            {
                return SecretRefusal.ControlCharacter;
            }
            place += length;
        }
        DropHalf();
        return Put(text);
    }

    /// <summary>
    /// Puts a typed text in place of the selection. Windows can send an emoji in two halves:
    /// the first waits in the text for the second, and goes when something else comes.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>Why it was refused, or null.</returns>
    internal SecretRefusal? Type(ReadOnlySpan<char> text)
    {
        // A mark behind the half joins it, and the caret then stands behind the mark.
        var waits = _half > 0 && Start == End && Start == SecretCharacters.Snap(Text, _half);
        if (waits && text is [var second] && char.IsLowSurrogate(second))
        {
            Move(_half, select: false);
            var refusal = Put(text);
            if (refusal is not null)
            {
                DropHalf();
            }
            return refusal;
        }
        DropHalf();
        if (text is not [var first] || !char.IsHighSurrogate(first))
        {
            return Insert(text);
        }
        var place = Start;
        var refused = Put(text);
        _half = refused is null ? place + 1 : 0;
        return refused;
    }

    /// <summary>Puts a stored text, exactly as it is, in place of all that is there.</summary>
    /// <param name="text">The text.</param>
    /// <returns>False when it is over <see cref="LargestLoaded"/>; then nothing changed.</returns>
    internal bool Load(ReadOnlySpan<char> text)
    {
        if (text.Length > LargestLoaded)
        {
            return false;
        }
        Replace(0, Text.Length, text);
        return true;
    }

    /// <summary>Deletes the selection, or from the caret to a place.</summary>
    /// <param name="place">The place, between two characters.</param>
    /// <returns>False when there was nothing to delete.</returns>
    internal bool Delete(int place)
    {
        var (start, end) =
            Caret != Anchor ? (Start, End) : (Math.Min(Caret, place), Math.Max(Caret, place));
        if (start == end)
        {
            return false;
        }
        var half = DropHalf();
        Replace(Without(half, start), Without(half, end), default);
        return true;
    }

    /// <summary>The place one character or word to the left of the caret.</summary>
    /// <param name="word">True for a word.</param>
    internal int Left(bool word) =>
        !word ? SecretCharacters.Before(Text, Caret)
        : IsOneWord ? 0
        : SecretCharacters.WordBefore(Text, Caret);

    /// <summary>The place one character or word to the right of the caret.</summary>
    /// <param name="word">True for a word.</param>
    internal int Right(bool word) =>
        !word ? SecretCharacters.After(Text, Caret)
        : IsOneWord ? Text.Length
        : SecretCharacters.WordAfter(Text, Caret);

    /// <summary>Moves the caret.</summary>
    /// <param name="place">The place, between two characters.</param>
    /// <param name="select">True to extend the selection.</param>
    internal void Move(int place, bool select)
    {
        Caret = place;
        if (!select)
        {
            Anchor = place;
        }
    }

    /// <summary>Selects the word at a place.</summary>
    /// <param name="place">The place.</param>
    internal void SelectWord(int place) =>
        (Anchor, Caret) = IsOneWord ? (0, Text.Length) : SecretCharacters.WordAt(Text, place);

    /// <summary>Selects everything.</summary>
    internal void SelectAll() => (Anchor, Caret) = (0, Text.Length);

    /// <summary>
    /// Copies the text, without a half that waits, for a caller, who owns and disposes the copy.
    /// </summary>
    internal SecretText Copy()
    {
        if (_half == 0)
        {
            return new(Text);
        }
        var whole = new SecretBuffer();
        try
        {
            whole.Replace(0, 0, Text);
            whole.Replace(_half - 1, 1, default);
            return new(whole.Span);
        }
        finally
        {
            whole.Clear();
        }
    }

    /// <summary>Lets the caller look at the text, without a half that waits.</summary>
    /// <param name="value">Passed on.</param>
    /// <param name="read">Reads the text.</param>
    internal void Read<T>(T value, ReadOnlySpanAction<char, T> read)
    {
        if (_half == 0)
        {
            read(Text, value);
            return;
        }
        using var whole = Copy();
        read(whole.Span, value);
    }

    /// <summary>Compares two texts, each without a half that waits.</summary>
    /// <param name="other">The other text.</param>
    internal bool HasSameText(SecretEditor other)
    {
        if (_half == 0 && other._half == 0)
        {
            return Same(Text, other.Text);
        }
        using var one = Copy();
        using var two = other.Copy();
        return Same(one.Span, two.Span);

        static bool Same(ReadOnlySpan<char> one, ReadOnlySpan<char> two) =>
            CryptographicOperations.FixedTimeEquals(
                MemoryMarshal.AsBytes(one),
                MemoryMarshal.AsBytes(two)
            );
    }

    /// <summary>
    /// Returns how many units at the start and at the end of the text did not change since the last
    /// call.
    /// </summary>
    internal (int Start, int End) TakeKept()
    {
        var kept = (_keptStart, _keptEnd);
        (_keptStart, _keptEnd) = (int.MaxValue, int.MaxValue);
        return kept;
    }

    /// <summary>Clears the text.</summary>
    internal void Clear()
    {
        if (!Text.IsEmpty)
        {
            Version++;
        }
        _half = 0;
        (_keptStart, _keptEnd) = (0, 0);
        _buffer.Clear();
        Move(0, select: false);
    }

    /// <summary>Takes a first half that still waits out of the text.</summary>
    /// <returns>Where it was, or the end of the text.</returns>
    private int DropHalf()
    {
        if (_half == 0)
        {
            return Text.Length;
        }
        var half = _half - 1;
        var (caret, anchor) = (Without(half, Caret), Without(half, Anchor));
        Replace(half, half + 1, default);
        // Its neighbors can have joined.
        (Caret, Anchor) = (SecretCharacters.Snap(Text, caret), SecretCharacters.Snap(Text, anchor));
        return half;
    }

    /// <summary>Where a place is once the unit at another one is gone.</summary>
    private static int Without(int unit, int place) => place > unit ? place - 1 : place;

    private SecretRefusal? Put(ReadOnlySpan<char> text)
    {
        if (text.Length > LargestLength - (_buffer.Length - (End - Start)))
        {
            return SecretRefusal.TooLong;
        }
        Replace(Start, End, text);
        return null;
    }

    private void Replace(int start, int end, ReadOnlySpan<char> text)
    {
        Version++;
        _half = 0;
        _keptStart = Math.Min(_keptStart, start);
        _keptEnd = Math.Min(_keptEnd, _buffer.Length - end);
        _buffer.Replace(start, end - start, text);
        // A mark joins the character before it, and two neighbors can join after a deletion.
        Move(SecretCharacters.Snap(Text, start + text.Length), select: false);
    }
}
