namespace QKeyhold.Kdbx.IO;

/// <summary>The checksum of gzip (RFC 1952). It finds damage, not a change made on purpose.</summary>
internal static class Crc32
{
    /// <summary>The value before the first byte. The checksum is the inverted value after the last.</summary>
    internal const uint Start = uint.MaxValue;

    private static readonly uint[] _table = CreateTable();

    /// <summary>Adds bytes to a value.</summary>
    internal static uint Add(uint value, ReadOnlySpan<byte> bytes)
    {
        foreach (var each in bytes)
        {
            value = _table[(byte)(value ^ each)] ^ (value >> 8);
        }
        return value;
    }

    private static uint[] CreateTable()
    {
        var table = new uint[256];
        for (var i = 0U; i < table.Length; i++)
        {
            var value = i;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (value >> 1) ^ ((value & 1) * 0xEDB88320);
            }
            table[i] = value;
        }
        return table;
    }
}
