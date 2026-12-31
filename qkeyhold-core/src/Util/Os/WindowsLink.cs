using System.Buffers.Binary;
using System.Text;

namespace QKeyhold.Core.Util.Os;

/// <summary>What Windows stores instead of a file or folder, or beside it: a reparse point.</summary>
internal static class WindowsLink
{
    /// <summary>The most bytes of one.</summary>
    internal const int Longest = 16 * 1024;

    private const uint _reparsePoint = 0x400;

    /// <summary>
    /// The content is elsewhere: offline, fetched at the open, or fetched when it is read. Only the list of a
    /// folder has the second.
    /// </summary>
    private const uint _absent = 0x1000 | 0x40000 | 0x400000;

    private const uint _link = 0xA000000C;
    private const uint _junction = 0xA0000003;
    private const uint _deduplicated = 0x80000013;
    private const uint _cloud = 0x9000001A;

    /// <summary>The bits that tell the programs for cloud storage apart.</summary>
    private const uint _cloudPrograms = 0xF000;

    /// <summary>Tells where a link or junction leads, by what is stored for it.</summary>
    /// <param name="attributes">The attributes of the file or folder itself.</param>
    /// <param name="read">Reads the reparse point; not asked without one.</param>
    /// <returns>The target as it is stored, or empty for what is on this drive.</returns>
    /// <exception cref="IOException">
    /// A use of it would fetch the content, or nobody knows what it leads to.
    /// </exception>
    internal static string TargetOf(uint attributes, Func<byte[]> read)
    {
        RequireContent(attributes);
        if ((attributes & _reparsePoint) == 0)
        {
            return "";
        }
        var data = read();
        var tag = data.Length < 8 ? 0 : BinaryPrimitives.ReadUInt32LittleEndian(data);
        return tag switch
        {
            // With its content here, as the attributes say.
            _deduplicated => "",
            _ when (tag & ~_cloudPrograms) == _cloud => "",
            // A link has a number more before the names.
            _link => Name(data, 20),
            _junction => Name(data, 16),
            _ => throw new IOException("The kind of link is not known."),
        };
    }

    /// <summary>
    /// Refuses a file or folder of the cloud whose content is not here. A look at the content, or into such a
    /// folder, would ask the cloud.
    /// </summary>
    /// <param name="attributes">Its attributes, by the list of its folder or by itself.</param>
    /// <exception cref="IOException">It is one.</exception>
    internal static void RequireContent(uint attributes)
    {
        if ((attributes & _absent) != 0)
        {
            throw new IOException("The content is not on this computer.");
        }
    }

    /// <summary>
    /// The name the system follows. Another one beside it is only for display and can lead elsewhere.
    /// </summary>
    private static string Name(byte[] data, int start)
    {
        if (data.Length < start)
        {
            throw new IOException("The link is cut.");
        }
        var (from, length) = (
            start + BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(8)),
            BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(10))
        );
        return length > 0 && from + length <= data.Length
            ? Encoding.Unicode.GetString(data, from, length)
            : throw new IOException("The link is cut.");
    }
}
