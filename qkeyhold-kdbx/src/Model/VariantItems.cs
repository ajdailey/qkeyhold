using System.Buffers.Binary;

namespace QKeyhold.Kdbx.Model;

/// <summary>
/// The dictionary of the header. It keeps each value as the bytes of the file, so that one of an
/// unknown type is not lost.
/// </summary>
/// <param name="items">The items in the order of the file, each name once.</param>
public sealed class VariantItems(IReadOnlyList<VariantItem> items)
{
    /// <summary>The items in the order of the file.</summary>
    public IReadOnlyList<VariantItem> Items { get; } = items;

    /// <summary>Returns an unsigned 32-bit number, or null.</summary>
    /// <param name="name">The name of the item.</param>
    public uint? GetUInt32(string name) =>
        Find(name, VariantType.Unsigned32) is { } value
            ? BinaryPrimitives.ReadUInt32LittleEndian(value.Span)
            : null;

    /// <summary>Returns an unsigned 64-bit number, or null.</summary>
    /// <param name="name">The name of the item.</param>
    public ulong? GetUInt64(string name) =>
        Find(name, VariantType.Unsigned64) is { } value
            ? BinaryPrimitives.ReadUInt64LittleEndian(value.Span)
            : null;

    /// <summary>Returns bytes, or null.</summary>
    /// <param name="name">The name of the item.</param>
    public ReadOnlyMemory<byte>? GetBytes(string name) => Find(name, VariantType.Bytes);

    private ReadOnlyMemory<byte>? Find(string name, VariantType type)
    {
        foreach (var item in Items)
        {
            if (item.Name == name && item.Type == type)
            {
                return item.Value;
            }
        }
        return null;
    }
}

/// <summary>An item of a <see cref="VariantItems"/>.</summary>
/// <param name="Type">The type; it can be one this program does not know.</param>
/// <param name="Name">The name.</param>
/// <param name="Value">The bytes, of the length the type demands.</param>
public sealed record VariantItem(VariantType Type, string Name, ReadOnlyMemory<byte> Value);

/// <summary>The type of a value, by its number in the file.</summary>
public enum VariantType
{
    /// <summary>The end of the dictionary; no item has it.</summary>
    None = 0,

    /// <summary>An unsigned 32-bit number.</summary>
    Unsigned32 = 0x04,

    /// <summary>An unsigned 64-bit number.</summary>
    Unsigned64 = 0x05,

    /// <summary>One byte, 0 or 1.</summary>
    Boolean = 0x08,

    /// <summary>A 32-bit number.</summary>
    Signed32 = 0x0C,

    /// <summary>A 64-bit number.</summary>
    Signed64 = 0x0D,

    /// <summary>A text in UTF-8.</summary>
    Text = 0x18,

    /// <summary>Bytes.</summary>
    Bytes = 0x42,
}
