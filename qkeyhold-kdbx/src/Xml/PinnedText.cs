using System.Buffers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace QKeyhold.Kdbx.Xml;

/// <summary>
/// Holds characters of a library where they are in memory. The garbage collector would otherwise move them
/// and leave a copy that nobody can clear. A buffer of our own is allocated pinned and needs none of this.
/// </summary>
internal sealed class PinnedText : IDisposable
{
    private readonly Memory<char> _text;

    // Not readonly: a call of Dispose would then work on a copy.
    private MemoryHandle _handle;
    private bool _isReleased;

    /// <summary>Holds the characters from now on. What a collection has copied before stays.</summary>
    /// <param name="text">The whole array, best while it is empty.</param>
    internal PinnedText(Memory<char> text)
    {
        _text = text;
        _handle = text.Pin();
    }

    /// <summary>Clears characters whose owner did not dispose this; the handle has kept them.</summary>
    ~PinnedText() => Release();

    /// <summary>
    /// Clears the characters and then lets them go. Callable more than once: only the first call does it.
    /// </summary>
    public void Dispose()
    {
        Release();
        GC.SuppressFinalize(this);
    }

    private void Release()
    {
        if (_isReleased)
        {
            return;
        }
        _isReleased = true;
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(_text.Span));
        _handle.Dispose();
    }
}
