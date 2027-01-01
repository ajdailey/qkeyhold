using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using QKeyhold.App.View;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;

namespace QKeyhold.App.Browse;

/// <summary>What a search found.</summary>
/// <param name="Hits">For each entry of the list whether it was found.</param>
/// <param name="Count">The number found.</param>
internal sealed record SearchResult(bool[] Hits, int Count)
{
    /// <summary>What is wrong with the pattern, or null. Nothing was searched then.</summary>
    internal PatternDefect? Defect { get; init; }

    /// <summary>Whether the pattern took too long, so that entries are left out.</summary>
    internal bool IsCut { get; init; }
}

/// <summary>A mistake in a regular expression.</summary>
/// <param name="Error">The mistake.</param>
/// <param name="Place">The character before which it was found, counted from 1.</param>
internal sealed record PatternDefect(RegexParseError Error, int Place);

/// <summary>
/// Finds entries by title, user name, address, notes, tags, and the names of fields and attachments. It reads
/// no password and no protected field but the title. Call it on a worker. The stored texts pass through one
/// buffer, which it clears, and become no string.
/// </summary>
internal sealed class EntrySearch : IDisposable
{
    /// <summary>The longest time of one pattern on one text. The cancel waits for it too.</summary>
    internal static readonly TimeSpan MatchLimit = TimeSpan.FromMilliseconds(250);

    /// <summary>The longest time of a search with a pattern.</summary>
    internal static readonly TimeSpan SearchLimit = TimeSpan.FromSeconds(5);

    private const int _smallest = 1024;

    private readonly string[] _words;
    private readonly bool[] _seen;
    private readonly Regex? _pattern;
    private SecretCharacters _buffer = new(_smallest);

    private readonly CancellationToken _cancel;
    private readonly long _start = Stopwatch.GetTimestamp();

    private EntrySearch(string[] words, Regex? pattern, CancellationToken cancel)
    {
        (_words, _seen, _pattern) = (words, new bool[words.Length], pattern);
        _cancel = cancel;
    }

    /// <summary>Clears the buffer.</summary>
    public void Dispose() => _buffer.Dispose();

    /// <summary>Searches the entries a group lists.</summary>
    /// <param name="list">The list.</param>
    /// <param name="group">The group.</param>
    /// <param name="form">What to find; its text is not blank.</param>
    /// <param name="cancel">Ends the work.</param>
    /// <returns>Null when the list is out of date.</returns>
    /// <exception cref="ObjectDisposedException">The database was disposed.</exception>
    internal static SearchResult? Run(
        DatabaseList list,
        GroupItem group,
        SearchForm form,
        CancellationToken cancel
    )
    {
        var hits = new bool[list.Entries.Count];
        Regex? pattern = null;
        if (form.IsPattern)
        {
            try
            {
                // Not NonBacktracking, which overruns the limit.
                pattern = new Regex(
                    form.Text,
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                    MatchLimit
                );
            }
            catch (RegexParseException e)
            {
                return new SearchResult(hits, 0) { Defect = new PatternDefect(e.Error, e.Offset) };
            }
        }
        string[] words = pattern is null
            ? form.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            : [];
        using var search = new EntrySearch(words, pattern, cancel);
        var count = 0;
        try
        {
            for (var i = group.FirstEntry; i < group.EndEntry; i++)
            {
                cancel.ThrowIfCancellationRequested();
                if (!list.Lists(group, i))
                {
                    continue;
                }
                if (search.Finds(list, list.Entries[i], cancel) is not { } isFound)
                {
                    return null;
                }
                hits[i] = isFound;
                count += isFound ? 1 : 0;
            }
        }
        catch (RegexMatchTimeoutException)
        {
            return new SearchResult(hits, count) { IsCut = true };
        }
        return new SearchResult(hits, count);
    }

    private bool? Finds(DatabaseList list, EntryItem entry, CancellationToken cancel)
    {
        Array.Fill(_seen, false);
        if (
            Stored(entry.Title)
            || Stored(entry.UserName)
            || Stored(entry.Address)
            || Matches(entry.Tags)
        )
        {
            return true;
        }
        if (list.Describe(entry, cancel) is not { } details)
        {
            return null;
        }
        if (Stored(details.Notes))
        {
            return true;
        }
        foreach (var field in details.Fields)
        {
            if (Matches(field.Name))
            {
                return true;
            }
        }
        foreach (var attachment in details.Attachments)
        {
            if (Matches(attachment.Name))
            {
                return true;
            }
        }
        return false;
    }

    private bool Stored(IPrivateText? text)
    {
        if (text is null)
        {
            return false;
        }
        if (_buffer.Span.Length < text.Length)
        {
            _buffer.Dispose();
            _buffer = new SecretCharacters(text.Length);
        }
        var length = 0;
        try
        {
            length = text.CopyTo(_buffer.Span);
            return Matches(_buffer.Span[..length]);
        }
        finally
        {
            // The part in use only: one long text makes the buffer large for all that follow.
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(_buffer.Span[..length]));
        }
    }

    /// <summary>Whether a text completes the match of its entry: with the pattern, or with the last word.</summary>
    /// <exception cref="RegexMatchTimeoutException">The time of the text, or of the whole search, is over.</exception>
    private bool Matches(ReadOnlySpan<char> text)
    {
        // Here, as one entry can have any number of texts.
        _cancel.ThrowIfCancellationRequested();
        if (_pattern is not null && Stopwatch.GetElapsedTime(_start) > SearchLimit)
        {
            throw new RegexMatchTimeoutException("The search took too long");
        }
        if (text.IsEmpty)
        {
            return false;
        }
        if (_pattern is not null)
        {
            return _pattern.IsMatch(text);
        }
        var isComplete = true;
        for (var i = 0; i < _words.Length; i++)
        {
            _seen[i] = _seen[i] || text.Contains(_words[i], StringComparison.OrdinalIgnoreCase);
            isComplete &= _seen[i];
        }
        return isComplete;
    }
}
