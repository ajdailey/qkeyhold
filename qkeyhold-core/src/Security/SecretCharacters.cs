using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace QKeyhold.Core.Security;

/// <summary>
/// A buffer for characters on their way to a <see cref="SecretText"/> or to bytes. It is pinned, and one
/// thread at a time uses it.
/// </summary>
public sealed class SecretCharacters : IDisposable
{
    /// <summary>
    /// Gives each new array to a test, which later checks that it was cleared; null in the program.
    /// </summary>
    internal static AsyncLocal<Action<char[]>?> Made { get; } = new();

    /// <summary>Creates a buffer of zeros.</summary>
    /// <param name="length">The number of characters.</param>
    public SecretCharacters(int length)
    {
        Array = GC.AllocateArray<char>(length, pinned: true);
        Made.Value?.Invoke(Array);
    }

    /// <summary>Clears a buffer whose owner did not dispose it.</summary>
    ~SecretCharacters() => Clear();

    /// <summary>The buffer itself, for methods that take no span. Nobody keeps it.</summary>
    public char[] Array { get; }

    /// <summary>The buffer.</summary>
    public Span<char> Span => Array;

    /// <summary>Clears the characters; the buffer can be used again.</summary>
    public void Clear() => CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(Span));

    /// <summary>Clears the characters. Callable more than once.</summary>
    public void Dispose()
    {
        Clear();
        GC.SuppressFinalize(this);
    }
}
