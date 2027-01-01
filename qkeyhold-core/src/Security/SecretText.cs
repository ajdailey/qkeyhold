using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace QKeyhold.Core.Security;

/// <summary>
/// A password or another secret the user typed. Whoever receives it disposes it, which clears it.
/// The array is pinned, so the garbage collector leaves no copy behind when it moves objects.
/// </summary>
/// <remarks>
/// One owner: a single thread reads and disposes it. A dispose during a read on another thread gives
/// zeros without an error. The owner holds it in a <c>using</c> while it uses <see cref="Span"/>, or
/// the garbage collector can clear the text in the middle.
/// </remarks>
public sealed class SecretText : IDisposable
{
    private readonly char[] _text;
    private bool _disposed;

    /// <summary>
    /// Gives each new array to a test, which later checks that it was cleared; null in the program.
    /// </summary>
    internal static AsyncLocal<Action<char[]>?> Made { get; } = new();

    /// <summary>Copies a text; the caller clears its own where it can.</summary>
    /// <param name="text">The text.</param>
    public SecretText(ReadOnlySpan<char> text)
    {
        _text = GC.AllocateUninitializedArray<char>(text.Length, pinned: true);
        text.CopyTo(_text);
        Made.Value?.Invoke(_text);
    }

    /// <summary>Clears a text whose receiver did not dispose it.</summary>
    ~SecretText() => Clear();

    /// <summary>The text, until the object is disposed; the caller makes no string of it.</summary>
    /// <exception cref="ObjectDisposedException">It was cleared.</exception>
    public ReadOnlySpan<char> Span
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _text;
        }
    }

    /// <summary>Never the text.</summary>
    public override string ToString() => "(secret)";

    /// <summary>Clears the text. Callable more than once.</summary>
    public void Dispose()
    {
        _disposed = true;
        Clear();
        GC.SuppressFinalize(this);
    }

    private void Clear() =>
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(_text.AsSpan()));
}
