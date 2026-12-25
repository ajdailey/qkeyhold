using System.Buffers.Binary;
using System.Text;
using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Format;

/// <summary>Reads the dictionary of the KDBX 4 header.</summary>
internal static class VariantReader
{
    private static readonly UTF8Encoding _strict = new(false, throwOnInvalidBytes: true);

    /// <summary>Reads a dictionary.</summary>
    /// <param name="bytes">The value of the header field.</param>
    /// <param name="mostItems">The most items.</param>
    /// <param name="findings">Learns of a newer version, unknown types and bytes at the end.</param>
    internal static VariantItems Read(ReadOnlyMemory<byte> bytes, int mostItems, Findings findings)
    {
        var rest = bytes;
        var version = BinaryPrimitives.ReadUInt16LittleEndian(Take(ref rest, 2).Span);
        if (version >> 8 != 1)
        {
            throw new KdbxException(DatabaseError.UnsupportedVersion);
        }
        if ((version & 0xFF) != 0)
        {
            findings.Add(ReadOnlyReason.UnknownHeaderItem);
        }
        var items = new List<VariantItem>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        while ((VariantType)Take(ref rest, 1).Span[0] is var type && type != VariantType.None)
        {
            var name = Name(Take(ref rest, Length(ref rest)).Span);
            var value = Take(ref rest, Length(ref rest));
            Demand(names.Add(name));
            if (items.Count == mostItems)
            {
                throw new KdbxException(DatabaseError.TooLarge);
            }
            if (!Enum.IsDefined(type))
            {
                findings.Add(ReadOnlyReason.UnknownHeaderItem);
            }
            Demand(Size(type) is not { } size || value.Length == size);
            items.Add(new VariantItem(type, name, value));
        }
        if (rest.Length > 0)
        {
            findings.Add(ReadOnlyReason.UnknownHeaderItem);
        }
        return new VariantItems(items);
    }

    private static int Length(ref ReadOnlyMemory<byte> rest) =>
        BinaryPrimitives.ReadInt32LittleEndian(Take(ref rest, sizeof(int)).Span);

    private static ReadOnlyMemory<byte> Take(ref ReadOnlyMemory<byte> rest, int length)
    {
        Demand(length >= 0 && length <= rest.Length);
        var taken = rest[..length];
        rest = rest[length..];
        return taken;
    }

    private static string Name(ReadOnlySpan<byte> bytes)
    {
        try
        {
            return _strict.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            throw new KdbxException(DatabaseError.InvalidContent);
        }
    }

    private static int? Size(VariantType type) =>
        type switch
        {
            VariantType.Unsigned32 or VariantType.Signed32 => sizeof(int),
            VariantType.Unsigned64 or VariantType.Signed64 => sizeof(long),
            VariantType.Boolean => 1,
            _ => null,
        };

    private static void Demand(bool valid)
    {
        if (!valid)
        {
            throw new KdbxException(DatabaseError.InvalidContent);
        }
    }
}
