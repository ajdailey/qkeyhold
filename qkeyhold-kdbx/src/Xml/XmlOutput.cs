using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Unicode;
using QKeyhold.Core.Cryptography;
using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Xml;

/// <summary>
/// Writes the document as UTF-8 without a string of a value. Protected values go through the key
/// stream in the order they are written.
/// </summary>
/// <remarks>
/// <c>XmlWriter</c> would keep every value in buffers nobody clears.
/// </remarks>
internal sealed class XmlOutput : IDisposable
{
    /// <summary>A multiple of 3, so that only the last part of a value has padding in Base64.</summary>
    private const int PartBytes = 3 << 10;

    private readonly ContentOutput _output;
    private readonly IStreamCipher _cipher;
    private readonly byte[] _part = GC.AllocateArray<byte>(PartBytes, pinned: true);
    private readonly SecretRead<int> _writeText;
    private readonly SecretRead<int> _writeBase64;
    private readonly SecretRead<int> _writeEncrypted;
    private int _depth = -1;
    private int _unknown;

    /// <summary>Creates the output.</summary>
    /// <param name="output">Receives the bytes.</param>
    /// <param name="cipher">The key stream of the protected values.</param>
    internal XmlOutput(ContentOutput output, IStreamCipher cipher)
    {
        _output = output;
        _cipher = cipher;
        // One of each for all values.
        _writeText = bytes => WriteText(bytes, inAttribute: false);
        _writeBase64 = bytes => WriteBase64(bytes, isEncrypted: false);
        _writeEncrypted = bytes => WriteBase64(bytes, isEncrypted: true);
    }

    /// <summary>Tells whether the buffer is zero, for tests.</summary>
    internal bool IsCleared => !_part.AsSpan().ContainsAnyExcept((byte)0);

    /// <summary>Checks a number of objects against the limits of the reader.</summary>
    internal void CheckObjects(int count) => _output.Budget.CheckObjects(count);

    /// <summary>Writes what stands before the root element.</summary>
    internal void WriteDeclaration() =>
        _output.Write("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?>\n"u8);

    /// <summary>Starts an element that holds elements.</summary>
    /// <param name="name">Its name, which <see cref="XmlOutputChildren.End"/> gets again.</param>
    /// <param name="node">Has the elements this program does not know.</param>
    internal XmlOutputChildren Enter(ReadOnlySpan<byte> name, KdbxNode node)
    {
        _output.Budget.Retain(ModelSize.Of(node));
        Start(name);
        return new XmlOutputChildren(this, node.UnknownElements);
    }

    internal void Start(ReadOnlySpan<byte> name)
    {
        _output.Write("<"u8);
        _output.Write(name);
        _output.Write(">"u8);
        Count();
    }

    internal void End(ReadOnlySpan<byte> name)
    {
        _output.Write("</"u8);
        _output.Write(name);
        _output.Write(">"u8);
        _depth--;
    }

    /// <summary>Writes an element with a number as its content.</summary>
    internal void Number<T>(ReadOnlySpan<byte> name, T value)
        where T : IUtf8SpanFormattable
    {
        Start(name);
        WriteNumber(value);
        End(name);
    }

    /// <summary>Writes an element with a time: the seconds since the year 1 in Base64.</summary>
    internal void Time(ReadOnlySpan<byte> name, DateTime value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, value.Ticks / TimeSpan.TicksPerSecond);
        Start(name);
        WriteBase64(bytes, isEncrypted: false);
        End(name);
    }

    /// <summary>Writes an element with a UUID.</summary>
    internal void Id(ReadOnlySpan<byte> name, Guid value)
    {
        Span<byte> bytes = stackalloc byte[16];
        value.TryWriteBytes(bytes, bigEndian: true, out _);
        Start(name);
        WriteBase64(bytes, isEncrypted: false);
        End(name);
    }

    /// <summary>Writes an element with a text the reader turns into a number or the like.</summary>
    internal void Form(ReadOnlySpan<byte> name, string value)
    {
        Start(name);
        WriteText(value, inAttribute: false);
        End(name);
    }

    /// <summary>Writes an element with a text of the model.</summary>
    internal void Text(ReadOnlySpan<byte> name, string value)
    {
        _output.Budget.Retain(ModelSize.Of(value));
        Start(name);
        if (WriteText(value, inAttribute: false) > _output.Budget.TextBytes)
        {
            throw new KdbxException(DatabaseError.TooLarge);
        }
        End(name);
    }

    /// <summary>Writes an element with a value, encrypted when it is protected.</summary>
    internal void Value(ReadOnlySpan<byte> name, SecretValue value)
    {
        _output.Pool.Take(value.Length);
        if (!value.IsProtected)
        {
            Start(name);
            value.Read(_writeText);
            End(name);
            return;
        }
        _output.Write("<"u8);
        _output.Write(name);
        _output.Write(" Protected=\"True\">"u8);
        Count();
        value.Read(_writeEncrypted);
        End(name);
    }

    /// <summary>Writes an element with bytes in Base64.</summary>
    internal void Bytes(ReadOnlySpan<byte> name, SecretValue value)
    {
        _output.Pool.Take(value.Length);
        Start(name);
        value.Read(_writeBase64);
        End(name);
    }

    /// <summary>Writes the element that names the content of an attachment.</summary>
    internal void Reference(int number)
    {
        // The reader takes the empty value too.
        _output.Pool.Take(0);
        _output.Write("<Value Ref=\""u8);
        WriteNumber(number);
        _output.Write("\">"u8);
        Count();
        End("Value"u8);
    }

    /// <summary>Writes an element as it was in the file.</summary>
    internal void Unknown(UnknownElement element)
    {
        _unknown++;
        CheckObjects(_unknown);
        _output.Budget.Retain(ModelSize.Unknown + ModelSize.OfName(element.Name));
        var name = Encoding.UTF8.GetBytes(element.Name);
        var start = _output.Total;
        _output.Write("<"u8);
        _output.Write(name);
        foreach (var attribute in element.Attributes)
        {
            _output.Budget.Retain(ModelSize.OfAttribute(attribute.Name, attribute.Value));
            _output.Write(" "u8);
            _output.Write(Encoding.UTF8.GetBytes(attribute.Name));
            _output.Write("=\""u8);
            WriteText(attribute.Value, inAttribute: true);
            _output.Write("\""u8);
        }
        _output.Write(">"u8);
        _output.Budget.CheckTag(_output.Total - start);
        Count();
        foreach (var (text, child) in element.Content)
        {
            _output.Budget.Retain(ModelSize.UnknownPart);
            if (child is not null)
            {
                Unknown(child);
            }
            if (text is not null)
            {
                _output.Pool.Take(text.Length);
                // Its attribute is among the others.
                text.Read(text.IsProtected ? _writeEncrypted : _writeText);
            }
        }
        End(name);
    }

    public void Dispose() => CryptographicOperations.ZeroMemory(_part);

    private void Count()
    {
        _depth++;
        _output.Budget.SpendElement(_depth);
    }

    private void WriteNumber<T>(T value)
        where T : IUtf8SpanFormattable
    {
        // No number here has more characters.
        value.TryFormat(_output.GetSpan(32), out var count, default, CultureInfo.InvariantCulture);
        _output.Advance(count);
    }

    /// <summary>Writes a text and returns its length in UTF-8.</summary>
    private int WriteText(string text, bool inAttribute)
    {
        var rest = text.AsSpan();
        var total = 0;
        while (rest.Length > 0)
        {
            var status = Utf8.FromUtf16(
                rest,
                _part,
                out var read,
                out var written,
                replaceInvalidSequences: false
            );
            if (status is not (OperationStatus.Done or OperationStatus.DestinationTooSmall))
            {
                throw new WriteException(WriteError.InvalidText);
            }
            WriteText(_part.AsSpan(0, written), inAttribute);
            total += written;
            rest = rest[read..];
        }
        return total;
    }

    /// <summary>
    /// Writes characters, those with a meaning as references. CR is one of them, because a parser reads
    /// it as LF otherwise, and in an attribute tab and LF, which it reads as blanks there.
    /// </summary>
    private int WriteText(ReadOnlySpan<byte> text, bool inAttribute)
    {
        while (text.Length > 0)
        {
            var plain = XmlText.PlainLength(text);
            _output.Write(text[..plain]);
            text = text[plain..];
            if (text.Length == 0)
            {
                break;
            }
            _output.Write(
                text[0] switch
                {
                    (byte)'<' => "&lt;"u8,
                    (byte)'>' => "&gt;"u8,
                    (byte)'&' => "&amp;"u8,
                    (byte)'"' => "&quot;"u8,
                    (byte)'\t' => inAttribute ? "&#x9;"u8 : "\t"u8,
                    (byte)'\n' => inAttribute ? "&#xA;"u8 : "\n"u8,
                    (byte)'\r' => "&#xD;"u8,
                    _ => throw new WriteException(WriteError.InvalidText),
                }
            );
            text = text[1..];
        }
        return 0;
    }

    private int WriteBase64(ReadOnlySpan<byte> bytes, bool isEncrypted)
    {
        while (bytes.Length > 0)
        {
            var part = _part.AsSpan(0, Math.Min(bytes.Length, PartBytes));
            bytes[..part.Length].CopyTo(part);
            bytes = bytes[part.Length..];
            if (isEncrypted)
            {
                _cipher.Process(part);
            }
            var room = _output.GetSpan(Base64.GetMaxEncodedToUtf8Length(part.Length));
            Base64.EncodeToUtf8(part, room, out _, out var written);
            _output.Advance(written);
        }
        return 0;
    }
}

/// <summary>
/// Writes the children of an element. What is null in the model was not in the file and is left out.
/// An unknown element goes back to its place among its siblings.
/// </summary>
/// <param name="output">The document.</param>
/// <param name="unknown">The unknown children, by their place.</param>
internal sealed class XmlOutputChildren(XmlOutput output, IReadOnlyList<UnknownElement> unknown)
{
    private int _index;
    private int _next;

    /// <summary>Goes to the next child: call it before each that is written.</summary>
    internal XmlOutput Next()
    {
        while (_next < unknown.Count && unknown[_next].Index <= _index)
        {
            WriteUnknown();
        }
        _index++;
        return output;
    }

    internal void Text(ReadOnlySpan<byte> name, string? value)
    {
        if (value is not null)
        {
            Next().Text(name, value);
        }
    }

    private void Form(ReadOnlySpan<byte> name, string? value)
    {
        if (value is not null)
        {
            Next().Form(name, value);
        }
    }

    internal void Value(ReadOnlySpan<byte> name, SecretValue? value)
    {
        if (value is not null)
        {
            Next().Value(name, value);
        }
    }

    internal void Bytes(ReadOnlySpan<byte> name, SecretValue? value)
    {
        if (value is not null)
        {
            Next().Bytes(name, value);
        }
    }

    internal void Number<T>(ReadOnlySpan<byte> name, T? value)
        where T : struct, IUtf8SpanFormattable
    {
        if (value is { } number)
        {
            Next().Number(name, number);
        }
    }

    internal void Boolean(ReadOnlySpan<byte> name, bool? value) =>
        Form(
            name,
            value switch
            {
                true => "True",
                false => "False",
                null => null,
            }
        );

    internal void Inherited(ReadOnlySpan<byte> name, KdbxInherited? value) =>
        Form(
            name,
            value switch
            {
                KdbxInherited.Yes => "true",
                KdbxInherited.No => "false",
                KdbxInherited.Inherit => "null",
                _ => null,
            }
        );

    internal void Id(ReadOnlySpan<byte> name, Guid? value)
    {
        if (value is { } id)
        {
            Next().Id(name, id);
        }
    }

    internal void Time(ReadOnlySpan<byte> name, DateTime? value)
    {
        if (value is { } time)
        {
            Next().Time(name, time);
        }
    }

    /// <summary>Writes the unknown children that are left and the end of the element.</summary>
    internal void End(ReadOnlySpan<byte> name)
    {
        while (_next < unknown.Count)
        {
            WriteUnknown();
        }
        output.End(name);
    }

    private void WriteUnknown()
    {
        output.Unknown(unknown[_next]);
        _next++;
        _index++;
    }
}
