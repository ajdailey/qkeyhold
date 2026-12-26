using System.Buffers;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Xml;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Xml;

namespace QKeyhold.Kdbx.Crypto;

/// <summary>
/// Takes the key out of a key file: XML 1.x and 2.x, 32 bytes, 64 hexadecimal digits, or the SHA-256
/// of any other file. <c>docs/format.md</c> lists the edge cases.
/// </summary>
internal static class KeyFile
{
    private const int KeyBytes = 32;

    /// <summary>The start of the SHA-256 of the key that a 2.x file carries.</summary>
    private const int CheckBytes = 4;

    /// <summary>
    /// The most bytes the XML parser may take, which bounds its memory, nesting and attributes. Key
    /// files have a few hundred.
    /// </summary>
    internal const int MostXmlBytes = 1 << 16;

    /// <summary>
    /// Both clients accept a key file with comments, and nothing of it is written back.
    /// </summary>
    private static readonly XmlReaderSettings _settings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        CloseInput = false,
    };

    /// <summary>Returns the key.</summary>
    /// <param name="file">The content of the file.</param>
    /// <param name="cancel">Ends the reading.</param>
    /// <exception cref="KdbxException">
    /// <see cref="DatabaseError.DamagedKeyFile"/>: it is a KeePass key file without a usable key.
    /// <see cref="DatabaseError.KeyFileTooLarge"/>: it is XML, and what it holds or whether it is a
    /// KeePass key file shows only behind <see cref="MostXmlBytes"/>.
    /// </exception>
    internal static SecretBytes ReadKey(SecretBytes file, CancellationToken cancel) =>
        file.Length == KeyBytes
            ? new SecretBytes(file.Span)
            : (file.Length == 2 * KeyBytes ? TryReadHex(file.Span) : null)
                ?? TryParse(file, cancel)
                ?? Hash(file);

    private static SecretBytes Hash(SecretBytes file)
    {
        var hash = new SecretBytes(SHA256.HashSizeInBytes);
        SHA256.HashData(file.Span, hash.Span);
        return hash;
    }

    /// <summary>Decodes hexadecimal digits, or returns null when there is something else.</summary>
    private static SecretBytes? TryReadHex(ReadOnlySpan<byte> digits)
    {
        if (digits.Length == 0 || digits.Length % 2 != 0)
        {
            return null;
        }
        var key = new SecretBytes(digits.Length / 2);
        if (Convert.FromHexString(digits, key.Span, out _, out _) == OperationStatus.Done)
        {
            return key;
        }
        key.Dispose();
        return null;
    }

    /// <summary>Returns null when the file is no XML or has another root element.</summary>
    private static SecretBytes? TryParse(SecretBytes file, CancellationToken cancel)
    {
        // XML starts with a mark or a tag; this spares the parser the arbitrary files.
        var start = file.Span.IndexOfAnyExcept(" \t\r\n"u8);
        if (start < 0 || file.Span[start] is not ((byte)'<' or 0xEF or 0xFE or 0xFF))
        {
            return null;
        }
        try
        {
            return TryReadUtf8(file, cancel, out var key) ? key : TryReadOther(file, cancel);
        }
        catch (KdbxException e) when (e.Error != DatabaseError.KeyFileTooLarge)
        {
            // An element where the key should be.
            throw new KdbxException(DatabaseError.DamagedKeyFile);
        }
    }

    /// <summary>
    /// Reads a file in UTF-8, as both clients write it, and leaves nothing of it in the parser.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="cancel">Ends the reading.</param>
    /// <param name="key">The key, or null when the root element is another one.</param>
    /// <returns>False when it names another encoding or is broken.</returns>
    private static bool TryReadUtf8(
        SecretBytes file,
        CancellationToken cancel,
        out SecretBytes? key
    )
    {
        key = null;
        using var stream = new SecretStream(file, cancel);
        using var input = new ParserInput(stream);
        try
        {
            // This reads the first part already.
            using var reader = XmlReader.Create(input, _settings);
            key = TryReadXml(reader, true);
            return true;
        }
        catch (XmlException)
        {
            // The caller lets the parser read it another way.
            return false;
        }
    }

    /// <summary>
    /// Leaves the encoding to the parser, which then keeps the text of the file in memory. Returns null for a
    /// broken file too: both clients take the hash of one.
    /// </summary>
    private static SecretBytes? TryReadOther(SecretBytes file, CancellationToken cancel)
    {
        using var stream = new SecretStream(file, cancel);
        try
        {
            using var reader = XmlReader.Create(stream, _settings);
            return TryReadXml(reader, false);
        }
        catch (XmlException)
        {
            // Any file can be a key file, and one that is no XML has another key.
            return null;
        }
    }

    /// <summary>Returns null when the root element is another one.</summary>
    /// <param name="reader">The parser, in front of everything.</param>
    /// <param name="isUtf8">Whether to throw when the file names another encoding.</param>
    private static SecretBytes? TryReadXml(XmlReader reader, bool isUtf8)
    {
        reader.Read();
        if (
            isUtf8
            && reader.NodeType == XmlNodeType.XmlDeclaration
            && reader.GetAttribute("encoding") is { } encoding
            && !encoding.Equals("utf-8", StringComparison.OrdinalIgnoreCase)
        )
        {
            throw new XmlException();
        }
        using var data = new SecretBuffer();
        if (reader.MoveToContent() != XmlNodeType.Element || reader.Name != "KeyFile")
        {
            return null;
        }
        var (version, check) = ReadElements(reader, data);
        return Decode(version, check, data);
    }

    private static (string Version, string? Check) ReadElements(XmlReader reader, SecretBuffer data)
    {
        var version = "";
        string? check = null;
        var parent = "";
        // To the end, because a file broken after the key is no XML.
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }
            if (reader is { Depth: 1 })
            {
                parent = reader.Name;
            }
            else if (reader is { Depth: 2, Name: "Version" } && parent == "Meta")
            {
                using var content = reader.ReadSubtree();
                content.Read();
                version = content.ReadElementContentAsString();
            }
            else if (reader is { Depth: 2, Name: "Data" } && parent == "Key" && data.Length == 0)
            {
                check = reader.GetAttribute("Hash");
                using var content = reader.ReadSubtree();
                content.Read();
                using var part = XmlCursor.NewPart();
                XmlCursor.ReadText(content, data, part);
            }
        }
        return (version, check);
    }

    private static SecretBytes Decode(string version, string? check, SecretBuffer data)
    {
        var text = data.Span;
        var length = 0;
        foreach (var each in text)
        {
            if (each is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n'))
            {
                text[length] = each;
                length++;
            }
        }
        text = text[..length];
        var key = version switch
        {
            ['1', '.', ..] => TryReadBase64(text),
            ['2', '.', ..] => TryReadHex(text),
            _ => null,
        };
        if (key is null || (version[0] == '2' && !Matches(key, check)))
        {
            key?.Dispose();
            throw new KdbxException(DatabaseError.DamagedKeyFile);
        }
        return key;
    }

    private static SecretBytes? TryReadBase64(ReadOnlySpan<byte> text)
    {
        using var decoded = new SecretBytes(Base64.GetMaxDecodedFromUtf8Length(text.Length));
        return
            text.Length > 0
            && Base64.DecodeFromUtf8(text, decoded.Span, out _, out var written)
                == OperationStatus.Done
            ? new SecretBytes(decoded.Span[..written])
            : null;
    }

    /// <summary>A 2.x file without the check is accepted, as KeePass does.</summary>
    private static bool Matches(SecretBytes key, string? check)
    {
        if (check is null)
        {
            return true;
        }
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(key.Span, hash);
        Span<byte> expected = stackalloc byte[CheckBytes];
        return check.Length == 2 * CheckBytes
            && Convert.FromHexString(check, expected, out _, out _) == OperationStatus.Done
            && CryptographicOperations.FixedTimeEquals(expected, hash[..CheckBytes]);
    }

    /// <summary>Reads secret bytes without a copy of the whole, up to the limit.</summary>
    private sealed class SecretStream(SecretBytes bytes, CancellationToken cancel) : ReadOnlyStream
    {
        private int _position;

        public override int Read(Span<byte> buffer)
        {
            cancel.ThrowIfCancellationRequested();
            if (_position == MostXmlBytes && _position < bytes.Length)
            {
                throw new KdbxException(DatabaseError.KeyFileTooLarge);
            }
            var end = Math.Min(MostXmlBytes, bytes.Length);
            var count = Math.Min(buffer.Length, end - _position);
            bytes.Span.Slice(_position, count).CopyTo(buffer);
            _position += count;
            return count;
        }
    }
}
