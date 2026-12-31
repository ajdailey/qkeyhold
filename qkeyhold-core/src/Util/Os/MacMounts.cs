using System.Buffers.Binary;
using System.Text;

namespace QKeyhold.Core.Util.Os;

/// <summary>A mount of macOS.</summary>
/// <param name="Folder">Where it is.</param>
/// <param name="Type">The name of its file system.</param>
/// <param name="IsLocal">Whether the system calls it local. FUSE lets a share claim that.</param>
internal sealed record MacMount(string Folder, string Type, bool IsLocal);

/// <summary>The mounts of macOS as the kernel lists them from memory, which asks none of them.</summary>
internal sealed class MacMounts
{
    /// <summary>The bytes of one mount in the list.</summary>
    internal const int Size = 2168;

    private const int _flags = 64;
    private const int _type = 72;
    private const int _folder = 88;
    private const int _device = 1112;
    private const uint _localFlag = 0x1000;

    /// <summary>
    /// The folders below it are also those of <c>/</c>, and a mount in one of them can have either name.
    /// </summary>
    private const string _data = "/SYSTEM/VOLUMES/DATA";

    /// <summary>Names that lead to any file by a number, or change how the rest is read.</summary>
    private static readonly HashSet<string> _doubtful = ["/.VOL", "/.NOFOLLOW", "/.RESOLVE"];

    /// <summary>The types of drives. Every other one counts as a share.</summary>
    private static readonly HashSet<string> _local =
    [
        .. "apfs cd9660 exfat hfs msdos ntfs tmpfs udf".Split(' '),
    ];

    private readonly HashSet<string> _shares;

    /// <param name="list">What <see cref="Read"/> gives.</param>
    /// <exception cref="IOException">It has no root.</exception>
    internal MacMounts(IReadOnlyList<MacMount> list)
    {
        if (!list.Any(mount => mount.Folder == "/"))
        {
            throw new IOException("The list of mounts has no root.");
        }
        _shares =
        [
            .. list.Where(mount => !mount.IsLocal || !_local.Contains(mount.Type))
                .Select(mount => Key(mount.Folder)),
        ];
    }

    /// <summary>Tells whether a folder is the root of a mount that can be a share.</summary>
    /// <exception cref="ArgumentException">The name is no text.</exception>
    internal bool IsShare(string folder)
    {
        var key = Key(folder);
        return _shares.Contains(key) || _doubtful.Contains(key);
    }

    /// <summary>Reads the list of the kernel.</summary>
    /// <param name="list">Mounts of <see cref="Size"/> bytes each.</param>
    /// <exception cref="IOException">It cannot be read.</exception>
    internal static IReadOnlyList<MacMount> Read(ReadOnlySpan<byte> list)
    {
        var mounts = new List<MacMount>();
        for (; !list.IsEmpty; list = list[Size..])
        {
            if (list.Length < Size)
            {
                throw new IOException("The list of mounts is cut.");
            }
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(list[_flags..]);
            mounts.Add(
                new MacMount(
                    Text(list[_folder.._device]),
                    Text(list[_type.._folder]),
                    (flags & _localFlag) != 0
                )
            );
        }
        return mounts;
    }

    private static string Text(ReadOnlySpan<byte> field) =>
        field.IndexOf((byte)0) is > 0 and var length
            ? Encoding.UTF8.GetString(field[..length])
            : throw new IOException("The list of mounts cannot be read.");

    private static string Key(string folder)
    {
        var key = UnixPath.Key(folder);
        return key.StartsWith(_data + "/", StringComparison.Ordinal) ? key[_data.Length..] : key;
    }
}
