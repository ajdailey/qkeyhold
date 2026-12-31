using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace QKeyhold.Ui.Secrets;

/// <summary>
/// Text under edit. The array is pinned, so the garbage collector leaves no copy when it moves
/// objects, and each part no longer in use is cleared at once.
/// </summary>
internal sealed class SecretBuffer
{
    private const int _smallest = 64;

    private static readonly AsyncLocal<Action<char[]>?> _created = new();

    private char[] _text = [];

    /// <summary>Clears a text whose owner forgot it.</summary>
    ~SecretBuffer() => Clear();

    /// <summary>For tests: receives each array in use. Null in the program.</summary>
    internal static Action<char[]>? Created
    {
        get => _created.Value;
        set => _created.Value = value;
    }

    /// <summary>The length in UTF-16 units.</summary>
    internal int Length { get; private set; }

    /// <summary>The text, until the next change.</summary>
    internal ReadOnlySpan<char> Span => _text.AsSpan(0, Length);

    /// <summary>The text, until the next change.</summary>
    internal ReadOnlyMemory<char> Memory => _text.AsMemory(0, Length);

    /// <summary>Never the text.</summary>
    public override string ToString() => "(secret)";

    /// <summary>Replaces a part of the text.</summary>
    /// <param name="start">Where the part starts.</param>
    /// <param name="length">Its length.</param>
    /// <param name="text">What takes its place; not a part of this buffer.</param>
    internal void Replace(int start, int length, ReadOnlySpan<char> text)
    {
        var rest = Span[(start + length)..];
        var total = checked(Length - length + text.Length);
        if (total <= _text.Length)
        {
            rest.CopyTo(_text.AsSpan(start + text.Length));
            text.CopyTo(_text.AsSpan(start));
            if (total < Length)
            {
                Zero(_text.AsSpan(total, Length - total));
            }
        }
        else
        {
            var larger = Create(Math.Max(total, checked(_text.Length * 2)));
            Span[..start].CopyTo(larger);
            text.CopyTo(larger.AsSpan(start));
            rest.CopyTo(larger.AsSpan(start + text.Length));
            Zero(_text);
            _text = larger;
        }
        Length = total;
    }

    /// <summary>Clears the text. The buffer can be used again.</summary>
    internal void Clear()
    {
        Zero(_text);
        Length = 0;
    }

    private static char[] Create(int length)
    {
        var text = GC.AllocateArray<char>(Math.Max(length, _smallest), pinned: true);
        Created?.Invoke(text);
        return text;
    }

    private static void Zero(Span<char> text) =>
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(text));
}
