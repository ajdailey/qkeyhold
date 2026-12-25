using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Memory;

namespace QKeyhold.Kdbx.Model;

/// <summary>
/// The value of a field or an attachment, valid until the database is disposed. The bytes are those
/// of the file: a text is UTF-8 with every character it had, invisible ones included.
/// </summary>
public sealed class SecretValue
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

    /// <summary>The bytes; the caller copies them into cleared memory only.</summary>
    /// <exception cref="ObjectDisposedException">The database was disposed.</exception>
    public ReadOnlySpan<byte> Span
    {
        get
        {
            ObjectDisposedException.ThrowIf(_pool.IsDisposed, this);
            return _bytes.Span;
        }
    }

    /// <summary>Decodes a text for one action; the caller disposes it.</summary>
    public SecretText ToText()
    {
        var characters = GC.AllocateUninitializedArray<char>(
            Encoding.UTF8.GetCharCount(Span),
            pinned: true
        );
        try
        {
            Encoding.UTF8.GetChars(Span, characters);
            return new SecretText(characters);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(characters.AsSpan()));
        }
    }

    /// <summary>Never the value.</summary>
    public override string ToString() => "(secret)";
}
