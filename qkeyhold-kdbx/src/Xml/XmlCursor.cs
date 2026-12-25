using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Xml;
using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Crypto;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Xml;

/// <summary>
/// Walks the document once and decrypts protected values where it meets them, which keeps the key
/// stream in document order. Each method that reads an element ends behind it.
/// </summary>
/// <param name="reader">The document.</param>
/// <param name="cipher">The key stream of the protected values.</param>
/// <param name="pool">Keeps the values.</param>
/// <param name="budget">Bounds elements and depth.</param>
/// <param name="findings">Learns of what this program does not know.</param>
internal sealed class XmlCursor(
    XmlReader reader,
    StreamCipher cipher,
    SecretPool pool,
    Budget budget,
    Findings findings
) : IDisposable
{
    private const int PartLength = 1024;

    private readonly SecretBuffer _value = new();

    /// <summary>Parts of a text, one array for the whole document.</summary>
    private readonly char[] _characters = NewPart();

    private int _unknown;

    private readonly byte[] _bytes = GC.AllocateArray<byte>(PartLength, pinned: true);

    /// <summary>
    /// No document type, no address is followed, and blanks stay, because a value can consist of
    /// them.
    /// </summary>
    internal static XmlReaderSettings Settings { get; } =
        new()
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            CloseInput = false,
        };

    /// <summary>The name of the element, or empty when it is in a namespace.</summary>
    internal string Name => reader.NamespaceURI.Length == 0 ? reader.LocalName : "";

    /// <summary>Moves to the root element, which must have the name.</summary>
    internal void MoveToRoot(string name)
    {
        budget.StartStep();
        if (reader.MoveToContent() != XmlNodeType.Element || Name != name)
        {
            throw new KdbxException(DatabaseError.InvalidContent);
        }
    }

    /// <summary>Reads to the end of the document.</summary>
    internal void MoveToEnd()
    {
        while (reader.Read()) { }
    }

    /// <summary>Enters the element to read its children.</summary>
    /// <param name="node">Receives the children this program does not know.</param>
    internal XmlChildren Enter(KdbxNode node)
    {
        Count();
        CheckAttributes([]);
        var depth = reader.IsEmptyElement ? -1 : reader.Depth;
        reader.Read();
        return new XmlChildren(this, node, depth);
    }

    /// <summary>Moves to the next child element, or behind the parent when there is none.</summary>
    /// <param name="depth">The depth of the parent.</param>
    internal bool MoveToChild(int depth)
    {
        while (true)
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                    return true;
                case XmlNodeType.EndElement when reader.Depth == depth:
                    reader.Read();
                    return false;
                case XmlNodeType.Text or XmlNodeType.CDATA:
                    findings.Add(ReadOnlyReason.UnknownContent);
                    break;
            }
            budget.StartStep();
            // The reader itself refuses a document that ends inside an element.
            reader.Read();
        }
    }

    /// <summary>Reads a text that is no secret.</summary>
    internal string ReadString()
    {
        Count();
        CheckAttributes([]);
        return reader.ReadElementContentAsString();
    }

    /// <summary>Reads a value that can be protected.</summary>
    internal SecretValue ReadValue()
    {
        Count();
        CheckAttributes(["Protected"]);
        if (IsMarked("Protected"))
        {
            return ReadProtected();
        }
        ReadText(reader, _value, _characters, budget);
        return pool.Take(_value, false);
    }

    /// <summary>Reads bytes in Base64.</summary>
    internal SecretValue ReadBytes()
    {
        Count();
        CheckAttributes([]);
        ReadBase64();
        return pool.Take(_value, false);
    }

    /// <summary>Reads a number attribute, or returns null when it is missing or no number.</summary>
    internal int? NumberAttribute(string name)
    {
        if (reader.GetAttribute(name) is not { } text)
        {
            return null;
        }
        var number = ValueText.Int32(text);
        if (number is null)
        {
            findings.Add(ReadOnlyReason.UnreadableValue);
        }
        return number;
    }

    /// <summary>Reads the content of an attachment, which can be compressed.</summary>
    internal SecretValue ReadAttachment()
    {
        Count();
        CheckAttributes(["ID", "Ref", "Compressed", "Protected"]);
        var isProtected = IsMarked("Protected");
        var isCompressed = IsMarked("Compressed");
        ReadBase64();
        if (isProtected)
        {
            cipher.Process(_value.Span);
        }
        // KeePassXC marks an empty attachment as compressed too.
        if (!isCompressed || _value.Length == 0)
        {
            return pool.Take(_value, isProtected);
        }
        using var expanded = new SecretBuffer();
        using var stream = _value.AsStream();
        using var gzip = new GZipStream(stream, CompressionMode.Decompress);
        int count;
        while ((count = gzip.Read(expanded.GetSpan())) > 0)
        {
            budget.SpendBytes(count);
            expanded.Advance(count);
        }
        // .NET ends without an error where the data is cut. The last 4 bytes are the length.
        if (
            _value.Length < sizeof(int)
            || BinaryPrimitives.ReadInt32LittleEndian(_value.Span[^sizeof(int)..])
                != expanded.Length
        )
        {
            throw new KdbxException(DatabaseError.InvalidContent);
        }
        _value.Clear();
        return pool.Take(expanded, isProtected);
    }

    /// <summary>Notes something the document should not hold.</summary>
    internal void Note(ReadOnlyReason reason) => findings.Add(reason);

    /// <summary>Checks a number of objects.</summary>
    internal void CheckObjects(int count) => budget.CheckObjects(count);

    /// <summary>Reads an element without a place in the model.</summary>
    /// <param name="index">Its place among its siblings.</param>
    internal UnknownElement ReadUnknown(int index)
    {
        Count();
        _unknown++;
        budget.CheckObjects(_unknown);
        var name = reader.Name;
        var attributes = new List<AttributeText>();
        while (reader.MoveToNextAttribute())
        {
            attributes.Add(new AttributeText(reader.Name, reader.Value));
        }
        reader.MoveToElement();
        if (IsMarked("Protected"))
        {
            return new UnknownElement(
                index,
                name,
                attributes,
                [new UnknownContent(ReadProtected(), null)]
            );
        }
        var content = new List<UnknownContent>();
        if (reader.IsEmptyElement)
        {
            reader.Read();
            return new UnknownElement(index, name, attributes, content);
        }
        reader.Read();
        for (var children = 0; reader.NodeType != XmlNodeType.EndElement; )
        {
            if (reader.NodeType == XmlNodeType.Element)
            {
                content.Add(new UnknownContent(null, ReadUnknown(children)));
                children++;
            }
            else
            {
                AppendNode(reader, _value, _characters, budget);
                content.Add(new UnknownContent(pool.Take(_value, false), null));
            }
        }
        reader.Read();
        return new UnknownElement(index, name, attributes, content);
    }

    /// <summary>
    /// Keeps a known element whose value could not be read: its text is all that is left of it.
    /// </summary>
    internal UnknownElement Keep(int index, string name, string text)
    {
        findings.Add(ReadOnlyReason.UnreadableValue);
        var size = Encoding.UTF8.GetByteCount(text);
        Encoding.UTF8.GetBytes(text, _value.GetSpan(size + 1));
        _value.Advance(size);
        return new UnknownElement(
            index,
            name,
            [],
            [new UnknownContent(pool.Take(_value, false), null)]
        );
    }

    /// <summary>
    /// Reads the text of an element as UTF-8, without a string of it. The reader ends behind the
    /// element, or at its end when that is the end of the data.
    /// </summary>
    /// <param name="reader">The document, at the element.</param>
    /// <param name="target">Receives the text.</param>
    /// <param name="part">An array of <see cref="NewPart"/>, cleared on return.</param>
    /// <param name="budget">Learns of each part, or null for a file already in memory.</param>
    internal static void ReadText(
        XmlReader reader,
        SecretBuffer target,
        char[] part,
        Budget? budget = null
    )
    {
        if (reader.IsEmptyElement)
        {
            reader.Read();
            return;
        }
        reader.Read();
        while (reader.NodeType != XmlNodeType.EndElement)
        {
            if (reader.NodeType == XmlNodeType.Element)
            {
                throw new KdbxException(DatabaseError.InvalidContent);
            }
            AppendNode(reader, target, part, budget);
        }
        reader.Read();
    }

    /// <summary>A pinned array for the parts of a text.</summary>
    internal static char[] NewPart() => GC.AllocateArray<char>(PartLength, pinned: true);

    public void Dispose()
    {
        _value.Dispose();
        Array.Clear(_characters);
        Array.Clear(_bytes);
    }

    /// <summary>Adds the text of a node and moves to the next.</summary>
    private static void AppendNode(
        XmlReader reader,
        SecretBuffer target,
        char[] part,
        Budget? budget
    )
    {
        if (
            reader.NodeType
            is XmlNodeType.Text
                or XmlNodeType.CDATA
                or XmlNodeType.Whitespace
                or XmlNodeType.SignificantWhitespace
        )
        {
            // A part can end between the two halves of a character; the encoder keeps the first.
            var encoder = Encoding.UTF8.GetEncoder();
            int count;
            do
            {
                budget?.StartStep();
                count = reader.ReadValueChunk(part, 0, part.Length);
                var room = target.GetSpan(Encoding.UTF8.GetMaxByteCount(count));
                target.Advance(encoder.GetBytes(part.AsSpan(0, count), room, flush: count == 0));
            } while (count > 0);
            Array.Clear(part);
        }
        reader.Read();
    }

    private SecretValue ReadProtected()
    {
        ReadBase64();
        cipher.Process(_value.Span);
        return pool.Take(_value, true);
    }

    private void ReadBase64()
    {
        if (reader.IsEmptyElement)
        {
            reader.Read();
            return;
        }
        int count;
        while ((count = reader.ReadElementContentAsBase64(_bytes, 0, _bytes.Length)) > 0)
        {
            _bytes.AsSpan(0, count).CopyTo(_value.GetSpan(count));
            _value.Advance(count);
            budget.StartStep();
        }
        Array.Clear(_bytes);
    }

    private void Count() => budget.SpendElement(reader.Depth);

    /// <summary>
    /// Reads a mark. Another value than the two known is refused: to guess wrong would shift the key
    /// stream, and every later value would be wrong.
    /// </summary>
    private bool IsMarked(string attribute) =>
        reader.GetAttribute(attribute) is { } text
        && (ValueText.Boolean(text) ?? throw new KdbxException(DatabaseError.InvalidContent));

    /// <summary>
    /// Finds attributes this program does not know. A mark for protection on an element that never
    /// has one is refused: its content would have to use the key stream.
    /// </summary>
    private void CheckAttributes(ReadOnlySpan<string> known)
    {
        if (!known.Contains("Protected") && IsMarked("Protected"))
        {
            throw new KdbxException(DatabaseError.InvalidContent);
        }
        while (reader.MoveToNextAttribute())
        {
            if (!known.Contains(reader.Name))
            {
                findings.Add(ReadOnlyReason.UnknownContent);
            }
        }
        reader.MoveToElement();
    }
}
