using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace QKeyhold.Crypto;

/// <summary>
/// Working memory that holds key data, as words of 64 bits. The array is pinned, so the garbage
/// collector leaves no copy behind when it moves objects. The owner disposes it, which clears it, and
/// holds it in a <c>using</c> while its spans are in use.
/// </summary>
internal sealed class SecretWords : IDisposable
{
    private readonly ulong[] _words;

    /// <summary>
    /// Gives each new array to a test, which later checks that it was cleared; null in the program.
    /// </summary>
    internal static AsyncLocal<Action<ulong[]>?> Made { get; } = new();

    /// <summary>Creates zeros.</summary>
    /// <param name="count">The number of words, below 2^28: one span of bytes covers them.</param>
    internal SecretWords(int count)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(count, 1 << 28);
        _words = GC.AllocateArray<ulong>(count, pinned: true);
        Made.Value?.Invoke(_words);
    }

    /// <summary>Clears words whose owner did not dispose them.</summary>
    ~SecretWords() => Clear();

    /// <summary>The words.</summary>
    internal Span<ulong> Words => _words;

    /// <summary>The same memory as bytes.</summary>
    internal Span<byte> Bytes => MemoryMarshal.AsBytes(_words.AsSpan());

    /// <summary>Clears the words. Callable more than once.</summary>
    public void Dispose()
    {
        Clear();
        GC.SuppressFinalize(this);
    }

    private void Clear() => CryptographicOperations.ZeroMemory(Bytes);
}
