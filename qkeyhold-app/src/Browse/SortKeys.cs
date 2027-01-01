using QKeyhold.Core.Security;

namespace QKeyhold.App.Browse;

/// <summary>
/// The sort keys of private texts, one after the other in pinned memory, because a text can be read back from
/// its key. One thread uses it; a dispose clears the keys.
/// </summary>
/// <param name="count">The number of keys.</param>
internal sealed class SortKeys(int count) : IDisposable
{
    /// <summary>The bytes of an array that holds many keys.</summary>
    internal const int ChunkBytes = 1 << 20;

    private readonly List<SecretBytes> _chunks = [];
    private readonly Place[] _places = new Place[count];
    private int _used = ChunkBytes;

    /// <summary>Keeps a copy of a key.</summary>
    /// <param name="index">Its number.</param>
    /// <param name="key">The key, shorter than a chunk; the caller clears it.</param>
    internal void Set(int index, ReadOnlySpan<byte> key)
    {
        if (key.IsEmpty)
        {
            return;
        }
        if (_used + key.Length > ChunkBytes)
        {
            _chunks.Add(new SecretBytes(ChunkBytes));
            _used = 0;
        }
        key.CopyTo(_chunks[^1].Span[_used..]);
        _places[index] = new Place(_chunks.Count - 1, _used, key.Length);
        _used += key.Length;
    }

    /// <summary>Whether a key has no bytes.</summary>
    internal bool IsEmpty(int index) => _places[index].Length == 0;

    /// <summary>Compares two keys.</summary>
    internal int Compare(int left, int right) => Read(left).SequenceCompareTo(Read(right));

    /// <summary>Clears the keys.</summary>
    public void Dispose()
    {
        foreach (var chunk in _chunks)
        {
            chunk.Dispose();
        }
    }

    private ReadOnlySpan<byte> Read(int index)
    {
        var place = _places[index];
        return place.Length == 0 ? [] : _chunks[place.Chunk].Span.Slice(place.Start, place.Length);
    }

    private readonly record struct Place(int Chunk, int Start, int Length);
}
