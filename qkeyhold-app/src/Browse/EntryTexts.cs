using System.Globalization;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Core.Util;

namespace QKeyhold.App.Browse;

/// <summary>
/// Makes what a view shows of the stored texts. The only place where a private text of a database becomes a
/// string. Used by one thread at a time; the owner disposes it, which clears its buffer.
/// </summary>
/// <param name="clock">Tells the time and the time zone.</param>
internal sealed class EntryTexts(TimeProvider clock) : IDisposable
{
    /// <summary>The most characters of a text in a row.</summary>
    internal const int RowLength = 256;

    /// <summary>The most characters of a text of one line in the details.</summary>
    internal const int LineLength = 4096;

    /// <summary>The most characters of the notes in the details.</summary>
    internal const int NotesLength = 32768;

    /// <summary>What is read at most for each character shown; the rest can be what nobody sees.</summary>
    private const int _spare = 2;

    /// <summary>The most characters in which the computer of an address is looked for.</summary>
    private const int _longestHost = 8192;

    /// <summary>Stands for a text that goes on, and for a computer that could not be found.</summary>
    private const string _more = "...";

    private SecretCharacters _buffer = new(RowLength * _spare);

    /// <summary>Clears the buffer.</summary>
    public void Dispose() => _buffer.Dispose();

    /// <summary>The text of a cell in the table.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="column">Its column; that of the time has no text.</param>
    internal ShownText Cell(EntryItem entry, EntryColumn column)
    {
        var (text, part) = Source(entry, column);
        return (entry.Hidden & part) != 0 ? ShownText.Hidden
            : column == EntryColumn.Address ? Show(text, _longestHost / _spare, CleanHost)
            : Show(text, RowLength, CleanLine);
    }

    /// <summary>The text of one line in the details.</summary>
    internal ShownText Line(IPrivateText? text, bool isHidden) =>
        isHidden ? ShownText.Hidden : Show(text, LineLength, CleanLine);

    /// <summary>The whole address in the details.</summary>
    internal ShownText Address(IPrivateText? text, bool isHidden) =>
        isHidden ? ShownText.Hidden : Show(text, LineLength, static (address, length, isCut) =>
            {
                var shown = CleanLine(address, length, isCut);
                return shown with
                {
                    Marked = WebAddress.Mark(address, length * _spare) ?? shown.Marked,
                };
            });

    /// <summary>The notes.</summary>
    internal ShownText Notes(IPrivateText? text, bool isHidden) =>
        isHidden
            ? ShownText.Hidden
            : Show(text, NotesLength, static (notes, length, isCut) =>
                Clean(notes, length, lines: true, isCut)
            );

    /// <summary>A name that is a string in the model already.</summary>
    internal static ShownText Name(ReadOnlySpan<char> name) =>
        CleanStart(name, RowLength, lines: false);

    /// <summary>The value of a field that the file does not ask to hide.</summary>
    /// <param name="value">The value; the caller clears it.</param>
    internal static ShownText Value(ReadOnlySpan<char> value) =>
        CleanStart(value, LineLength, lines: true);

    /// <summary>
    /// Copies the start of what a cell shows, to sort by it. A hidden value gives nothing, because its place
    /// would tell something of it.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="column">Its column.</param>
    /// <param name="target">Receives the characters; the caller clears it.</param>
    /// <returns>The part of the target that holds them.</returns>
    internal static ReadOnlySpan<char> CopyCell(
        EntryItem entry,
        EntryColumn column,
        Span<char> target
    )
    {
        var (text, _) = Source(entry, column);
        ReadOnlySpan<char> copied = text is null ? [] : target[..text.CopyTo(target)];
        return
            column == EntryColumn.Address
            && WebAddress.Find(copied, isWhole: false, out var host)
                is AddressKind.Computer
                    or AddressKind.Unclear
            ? host
            : copied;
    }

    /// <summary>The day of a time in UTC, in the time zone of the user.</summary>
    internal string Day(DateTime? time) =>
        time is { } utc
            ? TimeZoneInfo
                .ConvertTimeFromUtc(
                    DateTime.SpecifyKind(utc, DateTimeKind.Utc),
                    clock.LocalTimeZone
                )
                .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : "";

    /// <summary>Whether a time in UTC has come.</summary>
    internal bool HasPassed(DateTime? time) => time <= clock.GetUtcNow().UtcDateTime;

    /// <summary>A number of bytes with its unit.</summary>
    internal static string Size(long bytes)
    {
        var (unit, size) = bytes switch
        {
            < 1 << 10 => (UiText.SizeBytes, 1L),
            < 1 << 20 => (UiText.SizeKilobytes, 1L << 10),
            < 1 << 30 => (UiText.SizeMegabytes, 1L << 20),
            _ => (UiText.SizeGigabytes, 1L << 30),
        };
        // Rounded up: a file is never shown smaller than it is.
        return Messages.Format(unit, (bytes + size - 1) / size);
    }

    private static (IPrivateText? Text, HiddenParts Part) Source(
        EntryItem entry,
        EntryColumn column
    ) =>
        column switch
        {
            EntryColumn.Title => (entry.Title, HiddenParts.None),
            EntryColumn.UserName => (entry.UserName, HiddenParts.UserName),
            EntryColumn.Address => (entry.Address, HiddenParts.Address),
            _ => throw new ArgumentOutOfRangeException(nameof(column)),
        };

    /// <summary>Makes what shows of a text or its start.</summary>
    private delegate ShownText Cleaner(ReadOnlySpan<char> start, int length, bool isCut);

    private ShownText Show(IPrivateText? text, int length, Cleaner clean)
    {
        if (text is null)
        {
            return ShownText.Empty;
        }
        // No larger than the text, as a table asks for many short ones.
        var size = Math.Min(length * _spare, Math.Max(RowLength * _spare, text.Length + 2));
        if (_buffer.Span.Length < size)
        {
            _buffer.Dispose();
            _buffer = new SecretCharacters(size);
        }
        var room = _buffer.Span[..size];
        try
        {
            var copied = text.CopyTo(room);
            return clean(room[..copied], length, copied >= room.Length - 1);
        }
        catch (ObjectDisposedException)
        {
            // The session ended while the view still asked. There is nothing to show any more.
            return ShownText.Empty;
        }
        finally
        {
            _buffer.Clear();
        }
    }

    private static ShownText CleanLine(ReadOnlySpan<char> text, int length, bool isCut) =>
        Clean(text, length, lines: false, isCut);

    /// <summary>
    /// The computer of a web address. What stands before it can look like another one, so it never shows alone.
    /// </summary>
    private static ShownText CleanHost(ReadOnlySpan<char> address, int length, bool isCut)
    {
        var kind = WebAddress.Find(address, !isCut, out var host);
        if (kind == AddressKind.Missing)
        {
            return new ShownText(_more);
        }
        if (kind == AddressKind.Other)
        {
            var start = CleanStart(address, RowLength, lines: false);
            return isCut && !start.Text.EndsWith(_more, StringComparison.Ordinal)
                ? start with
                {
                    Text = start.Text + _more,
                }
                : start;
        }
        // Without the path: the codes show what the cell shows.
        var shown = CleanEnd(host, RowLength);
        return kind == AddressKind.Login
            ? shown
            : shown with
            {
                Marked = WebAddress.MarkHost(host, kind == AddressKind.Unclear, RowLength * _spare)
                    ?? shown.Marked,
            };
    }

    private static ShownText CleanEnd(ReadOnlySpan<char> text, int length)
    {
        var start = Math.Max(0, text.Length - length);
        if (start > 0 && char.IsLowSurrogate(text[start]))
        {
            start++;
        }
        var shown = Clean(text[start..], length, lines: false, isCut: false);
        return shown with { Text = start > 0 ? _more + shown.Text : shown.Text, KeepsEnd = true };
    }

    private static ShownText CleanStart(ReadOnlySpan<char> text, int length, bool lines)
    {
        var most = length * _spare;
        if (text.Length <= most)
        {
            return Clean(text, length, lines, false);
        }
        // Not between the two halves of a character.
        var start = text[..(char.IsHighSurrogate(text[most - 1]) ? most - 1 : most)];
        return Clean(start, length, lines, true);
    }

    private static ShownText Clean(ReadOnlySpan<char> text, int length, bool lines, bool isCut)
    {
        var clean = HostText.Clean(text, new HostTextOptions(length, lines));
        if (isCut && !clean.EndsWith(_more, StringComparison.Ordinal))
        {
            clean += _more;
        }
        return new ShownText(clean, HostText.Mark(text, length * _spare, lines));
    }
}
