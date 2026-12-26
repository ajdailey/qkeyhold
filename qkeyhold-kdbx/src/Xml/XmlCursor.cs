using System.Buffers;
using System.Buffers.Text;
using System.Text;
using System.Xml;
using QKeyhold.Core.Cryptography;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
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
/// <param name="budget">Bounds elements, depth and memory.</param>
/// <param name="findings">Learns of what this program does not know.</param>
internal sealed class XmlCursor(
    XmlReader reader,
    IStreamCipher cipher,
    SecretPool pool,
    Budget budget,
    Findings findings
) : IDisposable
{
    private const int PartLength = 1024;

    private readonly SecretBuffer _value = new();

    /// <summary>Parts of a text, one array for the whole document.</summary>
    private readonly SecretCharacters _characters = NewPart();

    /// <summary>For compressed attachments, or null before the first.</summary>
    private GzipBuffers? _gzip;

    private int _unknown;

    /// <summary>
    /// No document type, no address is followed, and blanks stay, because a value can consist of
    /// them. Comments and processing instructions stay to be refused by <see cref="Move"/>.
    /// </summary>
    private static readonly XmlReaderSettings _settings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        CloseInput = false,
    };

    /// <summary>
    /// Opens a document in UTF-8. Bytes that are none end it with an <see cref="XmlException"/>, and so
    /// does UTF-16.
    /// </summary>
    /// <param name="document">The caller disposes it, behind the reader.</param>
    internal static XmlReader CreateReader(ParserInput document) =>
        XmlReader.Create(document, _settings);

    /// <summary>The name of the element, or empty when it is in a namespace.</summary>
    internal string Name => reader.NamespaceURI.Length == 0 ? LocalName : "";

    /// <summary>The name of the element whatever its namespace, as other programs read it.</summary>
    internal string LocalName => reader.LocalName;

    /// <summary>
    /// Moves to the root element, which must have the name. A document that declares another
    /// encoding than UTF-8 is refused: its text would be read wrong.
    /// </summary>
    internal void MoveToRoot(string name)
    {
        budget.StartStep();
        while (Move(reader) && reader.NodeType != XmlNodeType.Element)
        {
            if (
                reader.NodeType == XmlNodeType.XmlDeclaration
                && reader.GetAttribute("encoding") is { } encoding
                && !encoding.Equals("utf-8", StringComparison.OrdinalIgnoreCase)
            )
            {
                throw new KdbxException(DatabaseError.InvalidContent);
            }
        }
        if (reader.NodeType != XmlNodeType.Element || Name != name)
        {
            throw new KdbxException(DatabaseError.InvalidContent);
        }
    }

    /// <summary>Reads to the end of the document.</summary>
    internal void MoveToEnd()
    {
        while (Move(reader))
        {
            budget.StartStep();
        }
    }

    /// <summary>Enters the element to read its children.</summary>
    /// <param name="node">Receives the children this program does not know.</param>
    internal XmlChildren Enter(KdbxNode node)
    {
        Count();
        budget.Retain(ModelSize.Of(node));
        CheckAttributes([]);
        var depth = reader.IsEmptyElement ? -1 : reader.Depth;
        Move(reader);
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
                    Move(reader);
                    return false;
                case XmlNodeType.Text or XmlNodeType.CDATA:
                    findings.Add(ReadOnlyReason.UnknownContent);
                    break;
            }
            budget.StartStep();
            // The reader itself refuses a document that ends inside an element.
            Move(reader);
        }
    }

    /// <summary>Reads a text that is no secret and that the model keeps.</summary>
    internal string ReadString()
    {
        var text = ReadForm();
        budget.Retain(ModelSize.Of(text));
        return text;
    }

    /// <summary>Reads a text of which the model keeps the number, time or the like it stands for.</summary>
    internal string ReadForm()
    {
        Count();
        CheckAttributes([]);
        ReadText(reader, _value, _characters, budget, budget.TextBytes);
        var text = Encoding.UTF8.GetString(_value.Span);
        _value.Clear();
        return text;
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
    /// <param name="number">The attribute with the number of the content.</param>
    internal SecretValue ReadAttachment(string number)
    {
        Count();
        CheckAttributes([number, "Compressed", "Protected"]);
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
        using var gzip = new GzipContentStream(stream, budget, _gzip ??= new GzipBuffers());
        int count;
        while ((count = gzip.Read(expanded.GetSpan())) > 0)
        {
            // The parser has read all of it already; the limit on all expanded bytes holds.
            budget.StartStep();
            budget.SpendBytes(count);
            expanded.Advance(count);
        }
        _value.Clear();
        return pool.Take(expanded, isProtected);
    }

    /// <summary>Notes something the document should not hold.</summary>
    internal void Note(ReadOnlyReason reason) => findings.Add(reason);

    /// <summary>Counts memory of the model.</summary>
    internal void Retain(long bytes) => budget.Retain(bytes);

    /// <summary>Checks a number of objects.</summary>
    internal void CheckObjects(int count) => budget.CheckObjects(count);

    /// <summary>
    /// Reads an element without a place in the model. The number of an attachment in it is a reason not to
    /// save: attachments get new numbers, and one that only unknown content uses is left out.
    /// </summary>
    /// <param name="index">Its place among its siblings.</param>
    internal UnknownElement ReadUnknown(int index)
    {
        Count();
        _unknown++;
        budget.CheckObjects(_unknown);
        var name = reader.Name;
        budget.Retain(ModelSize.Unknown + ModelSize.OfName(name));
        var attributes = new List<AttributeText>();
        while (reader.MoveToNextAttribute())
        {
            var attribute = new AttributeText(reader.Name, reader.Value);
            budget.Retain(ModelSize.OfAttribute(attribute.Name, attribute.Value));
            attributes.Add(attribute);
            if (reader.LocalName == "Ref")
            {
                findings.Add(ReadOnlyReason.UnknownContent);
            }
        }
        reader.MoveToElement();
        if (IsMarked("Protected"))
        {
            budget.Retain(ModelSize.UnknownPart);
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
            Move(reader);
            return new UnknownElement(index, name, attributes, content);
        }
        Move(reader);
        for (var children = 0; reader.NodeType != XmlNodeType.EndElement; )
        {
            budget.Retain(ModelSize.UnknownPart);
            if (reader.NodeType == XmlNodeType.Element)
            {
                content.Add(new UnknownContent(null, ReadUnknown(children)));
                children++;
                continue;
            }
            // A text and a CDATA section beside it are one text.
            while (reader.NodeType is not (XmlNodeType.Element or XmlNodeType.EndElement))
            {
                AppendNode(reader, _value, _characters, budget, int.MaxValue);
            }
            content.Add(new UnknownContent(pool.Take(_value, false), null));
        }
        Move(reader);
        return new UnknownElement(index, name, attributes, content);
    }

    /// <summary>
    /// Keeps a known element whose value could not be read: its text is all that is left of it.
    /// </summary>
    internal UnknownElement Keep(int index, string name, string text)
    {
        findings.Add(ReadOnlyReason.UnreadableValue);
        budget.Retain(ModelSize.Unknown + ModelSize.UnknownPart + ModelSize.Of(name));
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
    /// <param name="part">A buffer of <see cref="NewPart"/>, which the caller disposes.</param>
    /// <param name="budget">Learns of each part, or null for a key file.</param>
    /// <param name="most">The most bytes of the text.</param>
    internal static void ReadText(
        XmlReader reader,
        SecretBuffer target,
        SecretCharacters part,
        Budget? budget = null,
        int most = int.MaxValue
    )
    {
        if (reader.IsEmptyElement)
        {
            Move(reader);
            return;
        }
        Move(reader);
        while (reader.NodeType != XmlNodeType.EndElement)
        {
            if (reader.NodeType == XmlNodeType.Element)
            {
                throw new KdbxException(DatabaseError.InvalidContent);
            }
            AppendNode(reader, target, part, budget, most);
        }
        Move(reader);
    }

    /// <summary>A buffer for the parts of a text; the receiver disposes it.</summary>
    internal static SecretCharacters NewPart() => new(PartLength);

    public void Dispose()
    {
        _value.Dispose();
        _characters.Dispose();
        _gzip?.Dispose();
    }

    /// <summary>
    /// Moves to the next node, or returns false at the end. Every move goes through here: a comment or
    /// a processing instruction has no place in the model, and no client writes one, so it is refused.
    /// </summary>
    private static bool Move(XmlReader reader)
    {
        var moved = reader.Read();
        return reader.NodeType is not (XmlNodeType.Comment or XmlNodeType.ProcessingInstruction)
            ? moved
            : throw new KdbxException(DatabaseError.InvalidContent);
    }

    /// <summary>Adds the text of a node and moves to the next.</summary>
    private static void AppendNode(
        XmlReader reader,
        SecretBuffer target,
        SecretCharacters part,
        Budget? budget,
        int most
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
                count = reader.ReadValueChunk(part.Array, 0, PartLength);
                var room = target.GetSpan(Encoding.UTF8.GetMaxByteCount(count));
                target.Advance(encoder.GetBytes(part.Span[..count], room, flush: count == 0));
                if (target.Length > most)
                {
                    throw new KdbxException(DatabaseError.TooLarge);
                }
            } while (count > 0);
            part.Clear();
        }
        Move(reader);
    }

    private SecretValue ReadProtected()
    {
        ReadBase64();
        cipher.Process(_value.Span);
        return pool.Take(_value, true);
    }

    /// <summary>
    /// Reads Base64 with blanks at most. The parser's own method drops what does not fit without an
    /// error.
    /// </summary>
    private void ReadBase64()
    {
        ReadText(reader, _value, _characters, budget);
        if (Base64.DecodeFromUtf8InPlace(_value.Span, out var count) != OperationStatus.Done)
        {
            throw new KdbxException(DatabaseError.InvalidContent);
        }
        _value.Truncate(count);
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
                budget.Retain(ModelSize.OfAttribute(reader.Name, reader.Value));
            }
        }
        reader.MoveToElement();
    }
}
