namespace QKeyhold.Testing;

/// <summary>
/// Random test cases that one seed repeats, which a cryptographic generator cannot do. The
/// generator behind a seeded <see cref="Random"/> does not change between versions of .NET. Never
/// use it for a key or a password, not even a mock one.
/// </summary>
/// <param name="seed">The number a failed test reports.</param>
internal sealed class SeededRandom(int seed)
{
    private readonly Random _random = new(seed);

#pragma warning disable CA5394 // The cases of a test are no secret.
    /// <summary>A number from 0 up to the largest one, which is left out.</summary>
    internal int Next() => _random.Next();

    /// <summary>A number from 0 up to the limit, which is left out.</summary>
    internal int Next(int limit) => _random.Next(limit);

    /// <summary>A number from the least one up to the limit, which is left out.</summary>
    internal int Next(int least, int limit) => _random.Next(least, limit);

    /// <summary>New random bytes.</summary>
    internal byte[] Bytes(int count)
    {
        var bytes = new byte[count];
        _random.NextBytes(bytes);
        return bytes;
    }

    /// <summary>A number of choices, each of which can come again.</summary>
    internal T[] GetItems<T>(T[] choices, int count) => _random.GetItems(choices, count);
#pragma warning restore CA5394
}
