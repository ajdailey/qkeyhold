using System.Buffers;
using System.Text;

namespace QKeyhold.Kdbx.Xml;

/// <summary>What characters a document can hold, and which of them stand for themselves.</summary>
internal static class XmlText
{
    /// <summary>The characters of ASCII without the control characters and those with a meaning.</summary>
    private static readonly SearchValues<byte> _plain = SearchValues.Create([
        .. Enumerable.Range(0x20, 0x60).Select(each => (byte)each).Except("<>&\""u8.ToArray()),
    ]);

    /// <summary>
    /// Returns how many bytes at the start stand for themselves. The byte behind them is one to be
    /// written as a reference, or belongs to a character no document can hold.
    /// </summary>
    /// <param name="text">A text in UTF-8.</param>
    internal static int PlainLength(ReadOnlySpan<byte> text)
    {
        var length = 0;
        while (length < text.Length)
        {
            var ascii = text[length..].IndexOfAnyExcept(_plain);
            if (ascii < 0)
            {
                return text.Length;
            }
            length += ascii;
            if (
                text[length] < 0x80
                || Rune.DecodeFromUtf8(text[length..], out var rune, out var count)
                    != OperationStatus.Done
                || rune.Value is 0xFFFE or 0xFFFF
            )
            {
                return length;
            }
            length += count;
        }
        return length;
    }

    /// <summary>
    /// Tells whether a document can hold a text outside of a protected value: no control characters but
    /// tab and line ends, no half of a character, not U+FFFE and U+FFFF.
    /// </summary>
    internal static bool IsStorable(ReadOnlySpan<char> text)
    {
        while (text.Length > 0)
        {
            if (
                Rune.DecodeFromUtf16(text, out var rune, out var count) != OperationStatus.Done
                || rune.Value is (< 0x20 and not (9 or 10 or 13)) or 0xFFFE or 0xFFFF
            )
            {
                return false;
            }
            text = text[count..];
        }
        return true;
    }
}
