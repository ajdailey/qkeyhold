using System.Buffers;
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

    private static readonly SearchValues<char> _hostEnds = SearchValues.Create("/\\?#");

    private SecretCharacters _buffer = new(RowLength * _spare);

    /// <summary>Clears the buffer.</summary>
    public void Dispose() => _buffer.Dispose();

    /// <summary>The text of a cell in the table.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="column">Its column; that of the time has no text.</param>
    internal ShownText Cell(EntryItem entry, EntryColumn column)
    {
        var (text, part) = Source(entry, column);
        return (entry.Hidden & part) != 0
            ? ShownText.Hidden
            : Show(text, RowLength, isAddress: column == EntryColumn.Address);
    }

    /// <summary>The text of one line in the details.</summary>
    internal ShownText Line(IPrivateText? text, bool isHidden) =>
        isHidden ? ShownText.Hidden : Show(text, LineLength);

    /// <summary>The notes.</summary>
    internal ShownText Notes(IPrivateText? text, bool isHidden) =>
        isHidden ? ShownText.Hidden : Show(text, NotesLength, lines: true);

    /// <summary>A name that is a string in the model already.</summary>
    internal static ShownText Name(ReadOnlySpan<char> name)
    {
        var most = RowLength * _spare;
        if (name.Length <= most)
        {
            return Clean(name, RowLength, false, false);
        }
        // Not between the two halves of a character.
        return Clean(
            name[..(char.IsHighSurrogate(name[most - 1]) ? most - 1 : most)],
            RowLength,
            false,
            true
        );
    }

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
        return column == EntryColumn.Address ? Host(copied, out _) : copied;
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

    /// <summary>
    /// The computer of a web address, without the name and password that can stand before it; every other
    /// text as it is. A browser takes a backslash for a slash.
    /// </summary>
    /// <param name="address">The address, or its start.</param>
    /// <param name="goesOn">Whether what follows the start would belong to the result.</param>
    internal static ReadOnlySpan<char> Host(ReadOnlySpan<char> address, out bool goesOn)
    {
        goesOn = true;
        ReadOnlySpan<char> rest;
        if (address.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            rest = address["https://".Length..];
        }
        else if (address.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            rest = address["http://".Length..];
        }
        else
        {
            return address;
        }
        var end = rest.IndexOfAny(_hostEnds);
        goesOn = end < 0;
        var host = goesOn ? rest : rest[..end];
        return host[(host.LastIndexOf('@') + 1)..];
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

    private ShownText Show(
        IPrivateText? text,
        int length,
        bool lines = false,
        bool isAddress = false
    )
    {
        if (text is null)
        {
            return ShownText.Empty;
        }
        if (_buffer.Span.Length < length * _spare)
        {
            _buffer.Dispose();
            _buffer = new SecretCharacters(length * _spare);
        }
        try
        {
            var room = _buffer.Span[..(length * _spare)];
            var copied = text.CopyTo(room);
            ReadOnlySpan<char> start = room[..copied];
            var goesOn = true;
            var shown = isAddress ? Host(start, out goesOn) : start;
            return Clean(shown, length, lines, goesOn && copied >= room.Length - 1);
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

    private static ShownText Clean(ReadOnlySpan<char> text, int length, bool lines, bool isCut)
    {
        var clean = HostText.Clean(text, new HostTextOptions(length, lines));
        if (isCut && !clean.EndsWith("...", StringComparison.Ordinal))
        {
            clean += "...";
        }
        return new ShownText(clean, HostText.Mark(text, length * _spare, lines));
    }
}
