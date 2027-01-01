using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Memory;

namespace QKeyhold.Kdbx.Model;

/// <summary>Uses the bytes of a <see cref="SecretValue"/>.</summary>
/// <typeparam name="T">What it makes of them.</typeparam>
/// <param name="bytes">The bytes, valid until the function returns.</param>
public delegate T SecretRead<out T>(ReadOnlySpan<byte> bytes);

/// <summary>
/// The value of a field or an attachment, valid until the database is disposed. A text is UTF-8 with
/// every character the document has, invisible ones included. Any thread may read it.
/// </summary>
public sealed class SecretValue : IPrivateText
{
    private readonly SecretPool _pool;
    private readonly ReadOnlyMemory<byte> _bytes;

    internal SecretValue(SecretPool pool, ReadOnlyMemory<byte> bytes, bool isProtected)
    {
        _pool = pool;
        _bytes = bytes;
        IsProtected = isProtected;
    }

    /// <summary>Whether the file asks to keep the value encrypted in the document and hidden.</summary>
    public bool IsProtected { get; }

    /// <summary>The number of bytes.</summary>
    public int Length => _bytes.Length;

    /// <summary>Whether a dispose of the database with this pool clears the value.</summary>
    internal bool IsOf(SecretPool pool) => _pool == pool;

    /// <summary>The same value, marked as protected.</summary>
    internal SecretValue Protected() => new(_pool, _bytes, isProtected: true);

    /// <summary>
    /// Gives the bytes to a function, which copies them into cleared memory only. The database can be
    /// disposed meanwhile: the function still sees the whole value, and the clearing follows it. It may
    /// read other values, which fails after a dispose, and may dispose the database itself.
    /// </summary>
    /// <param name="read">The function.</param>
    /// <returns>The result of the function.</returns>
    /// <exception cref="ObjectDisposedException">The database was disposed before the call.</exception>
    public T Read<T>(SecretRead<T> read) => _pool.Read(_bytes, read);

    /// <summary>Copies the bytes; the caller disposes the copy.</summary>
    /// <exception cref="ObjectDisposedException">The database was disposed.</exception>
    public SecretBytes ToBytes() => Read(static bytes => new SecretBytes(bytes));

    /// <summary>Decodes a text for one action; the caller disposes it.</summary>
    /// <exception cref="ObjectDisposedException">The database was disposed.</exception>
    public SecretText ToText() => Read(Decode);

    /// <inheritdoc/>
    public int CopyTo(Span<char> target) => _pool.Decode(_bytes, target);

    /// <summary>Never the value.</summary>
    public override string ToString() => "(secret)";

    private static SecretText Decode(ReadOnlySpan<byte> bytes)
    {
        var characters = GC.AllocateUninitializedArray<char>(
            Encoding.UTF8.GetCharCount(bytes),
            pinned: true
        );
        try
        {
            Encoding.UTF8.GetChars(bytes, characters);
            return new SecretText(characters);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(characters.AsSpan()));
        }
    }
}
