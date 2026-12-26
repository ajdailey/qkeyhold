namespace QKeyhold.Crypto;

/// <summary>
/// The blocks of one derivation, in arrays of 256 MiB at most: no array holds 16 GiB, and no span of
/// bytes 2 GiB. Disposing clears them.
/// </summary>
internal sealed class Argon2Memory : IDisposable
{
    /// <summary>2^18 blocks of 1 KiB.</summary>
    private const int PartBits = 18;

    private const int PartMask = (1 << PartBits) - 1;

    private readonly SecretWords[] _parts;

    /// <summary>Takes the memory.</summary>
    /// <param name="blocks">The number of blocks, at least 1.</param>
    /// <exception cref="OutOfMemoryException">There is not enough; nothing is kept.</exception>
    internal Argon2Memory(int blocks)
    {
        var parts = new List<SecretWords>();
        try
        {
            for (var left = blocks; left > 0; left -= 1 << PartBits)
            {
                parts.Add(new SecretWords(Math.Min(left, 1 << PartBits) * Argon2Block.Words));
            }
        }
        catch
        {
            parts.ForEach(part => part.Dispose());
            throw;
        }
        _parts = [.. parts];
    }

    /// <summary>A block, by its number over all lanes.</summary>
    internal Span<ulong> this[int block] =>
        _parts[block >> PartBits]
            .Words.Slice((block & PartMask) * Argon2Block.Words, Argon2Block.Words);

    public void Dispose()
    {
        foreach (var part in _parts)
        {
            part.Dispose();
        }
    }
}
