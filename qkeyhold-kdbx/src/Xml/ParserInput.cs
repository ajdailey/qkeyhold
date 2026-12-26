using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace QKeyhold.Kdbx.Xml;

/// <summary>
/// Gives the XML parser of .NET a document in UTF-8. The parser keeps the last part of the text in an
/// array of its own, and with KDBX 3.1 the key of the protected values in it stands in the file. It hands
/// that array over to be filled. From then on <see cref="PinnedText"/> holds it, until
/// <see cref="Dispose"/> clears it, whatever ended the reading. Dispose the parser first.
/// </summary>
/// <param name="source">The bytes, which stay the caller's.</param>
internal sealed class ParserInput(Stream source) : TextReader
{
    /// <summary>
    /// Bytes that are no UTF-8 end the reading. A mark at the start is taken out below.
    /// </summary>
    private readonly Decoder _decoder = new UTF8Encoding(false, true).GetDecoder();

    private readonly byte[] _bytes = GC.AllocateArray<byte>(1 << 12, pinned: true);

    /// <summary>One more than the bytes: the decoder can hold a part of a character back.</summary>
    private readonly char[] _characters = GC.AllocateArray<char>((1 << 12) + 1, pinned: true);

    /// <summary>
    /// The arrays of the parser: one, unless a name, a character reference or the blanks in a tag were longer
    /// than it.
    /// </summary>
    private readonly List<char[]> _given = [];

    private readonly List<PinnedText> _held = [];

    private int _start;
    private int _end;
    private bool _hasStarted;
    private bool _isAtEnd;

    /// <summary>The arrays the parser has handed over, for tests.</summary>
    internal IReadOnlyList<char[]> Given => _given;

    /// <exception cref="XmlException">The bytes are no UTF-8, as from the parser itself.</exception>
    public override int Read(char[] buffer, int index, int count)
    {
        if (!_given.Any(each => ReferenceEquals(each, buffer)))
        {
            // The first one is empty. A later one already has the start of what was too long for the one before,
            // and nothing in front of it. A collection between its creation and this line can leave a copy.
            _held.Add(new PinnedText(buffer));
            _given.Add(buffer);
        }
        while (_start == _end && !_isAtEnd)
        {
            Next();
        }
        count = Math.Min(count, _end - _start);
        _characters.AsSpan(_start, count).CopyTo(buffer.AsSpan(index));
        _start += count;
        return count;
    }

    protected override void Dispose(bool disposing)
    {
        CryptographicOperations.ZeroMemory(_bytes);
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(_characters.AsSpan()));
        foreach (var text in _held)
        {
            text.Dispose();
        }
        base.Dispose(disposing);
    }

    private void Next()
    {
        var count = source.Read(_bytes, 0, _bytes.Length);
        _isAtEnd = count <= 0;
        _start = 0;
        _end = 0;
        try
        {
            _end = _decoder.GetChars(_bytes.AsSpan(0, count), _characters, flush: _isAtEnd);
        }
        catch (DecoderFallbackException)
        {
            // Without the bytes, which the other exception holds.
            throw new XmlException("The text is no UTF-8.");
        }
        if (!_hasStarted && _end > 0)
        {
            _hasStarted = true;
            _start = _characters[0] == '\uFEFF' ? 1 : 0;
        }
    }
}
