using System.Globalization;
using System.Text.RegularExpressions;

namespace QKeyhold.Core.Util.Os;

/// <summary>The mounts of Linux as the kernel lists them, which asks none of them.</summary>
internal sealed partial class LinuxMounts
{
    /// <summary>
    /// The types on a drive or in the memory of this computer. Every other one counts as a share: those of
    /// the network, FUSE without a drive, autofs, which mounts at the first use, the folders a virtual
    /// machine gets from its host, and proc, whose links lead to places they do not name. What overlay and
    /// ecryptfs have below them is not looked at.
    /// </summary>
    private static readonly HashSet<string> _local =
    [
        .. (
            "bcachefs btrfs devtmpfs ecryptfs erofs exfat ext2 ext3 ext4 f2fs fuseblk hfs hfsplus iso9660 jfs msdos "
            + "nilfs2 ntfs ntfs3 overlay ramfs reiserfs rootfs squashfs tmpfs udf vfat xfs zfs"
        ).Split(' '),
    ];

    /// <summary>
    /// Those of them that find a folder under a name the list does not have: without the dots at its end, by a
    /// short name, or cut. A drive that only ignores case or the form of accents is not one:
    /// <see cref="UnixPath.Key"/> covers that.
    /// </summary>
    private static readonly HashSet<string> _renaming =
    [
        .. "exfat fuseblk hfs hfsplus iso9660 msdos ntfs ntfs3 vfat".Split(' '),
    ];

    /// <summary>
    /// The types that store no mode. NTFS does with <c>ntfs3</c>, and with <c>fuseblk</c> only as an option, which
    /// the list does not show.
    /// </summary>
    private static readonly HashSet<string> _withoutModes =
    [
        .. "exfat fuseblk msdos vfat".Split(' '),
    ];

    private readonly HashSet<string> _shares;
    private readonly ILookup<long, Mount> _byDevice;

    /// <param name="list">The content of <c>/proc/self/mountinfo</c>.</param>
    /// <exception cref="IOException">It is no such list.</exception>
    internal LinuxMounts(string list)
    {
        // Not by lines of .NET: a carriage return in a name is not escaped.
        var all = list.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(Read).ToList();
        _byDevice = all.ToLookup(mount => mount.Device);
        var mounts = all.ToLookup(mount => mount.Folder);
        if (!mounts.Contains("/"))
        {
            throw new IOException("The list of mounts has no root.");
        }
        // One that lies below another at the same folder is out of reach, but a process keeps the root it
        // started with.
        var reached = mounts
            .SelectMany(here =>
                here.Where(mount => here.Key == "/" || here.All(other => other.Parent != mount.Id))
            )
            .Select(mount => (Key: UnixPath.Key(mount.Folder), mount.Type))
            .ToList();
        _shares =
        [
            .. reached.Where(mount => !_local.Contains(mount.Type)).Select(mount => mount.Key),
        ];
        // A share in such a drive can be reached by a name nobody knows here, so all of the drive counts.
        _shares.UnionWith(
            reached
                .Where(mount => _renaming.Contains(mount.Type))
                .Select(mount => mount.Key)
                .Where(drive =>
                    _shares.Any(share =>
                        share.StartsWith(drive.TrimEnd('/') + "/", StringComparison.Ordinal)
                    )
                )
                .ToList()
        );
    }

    /// <summary>
    /// Tells whether a folder is the root of a mount that can be a share, or of a drive with one in it that can
    /// have more names than the list tells.
    /// </summary>
    /// <exception cref="ArgumentException">The name is no text.</exception>
    internal bool IsShare(string folder) => _shares.Contains(UnixPath.Key(folder));

    /// <summary>
    /// Tells whether a folder is on a drive that stores no mode and shows other accounts its files. The options
    /// of the mount give all folders of such a drive one mode, and all files one.
    /// </summary>
    /// <param name="folder">What the system says about the folder.</param>
    internal bool IsOpenDrive(UnixStatus folder)
    {
        const int others = 0b000_111_111;
        const int othersRead = 0b000_100_100;
        return (folder.Mode & others) != 0
            && _byDevice[folder.Device]
                .Any(mount =>
                    _withoutModes.Contains(mount.Type)
                    && (mount.HiddenFromFiles & othersRead) != othersRead
                );
    }

    /// <summary>
    /// The number, that of the parent, the device, the root in it, the folder and the options, then fields
    /// up to a dash, the type, the source and the options of the drive.
    /// </summary>
    private static Mount Read(string line)
    {
        var fields = line.Split(' ');
        var dash = Array.IndexOf(fields, "-");
        return dash > 5 && dash + 1 < fields.Length
            ? new Mount(
                fields[0],
                fields[1],
                Device(fields[2]),
                Escape().Replace(fields[4], Character),
                fields[dash + 1],
                FileMask(fields[^1])
            )
            : throw new IOException("The list of mounts cannot be read.");
    }

    /// <summary>Both parts of the number, in the form <see cref="UnixStatus.Device"/> has them.</summary>
    private static long Device(string field)
    {
        var parts = field.Split(':');
        return
            parts.Length == 2
            && uint.TryParse(parts[0], CultureInfo.InvariantCulture, out var major)
            && uint.TryParse(parts[1], CultureInfo.InvariantCulture, out var minor)
            ? major | ((long)minor << 32)
            : throw new IOException("The list of mounts cannot be read.");
    }

    /// <summary>The mode bits that the drive takes from its files, 0 when it does not list them.</summary>
    private static int FileMask(string options)
    {
        const string name = "fmask=";
        var mask = options
            .Split(',')
            .FirstOrDefault(option => option.StartsWith(name, StringComparison.Ordinal));
        return
            mask?[name.Length..] is { Length: > 0 and < 8 } digits
            && digits.All(digit => digit is >= '0' and <= '7')
            ? Convert.ToInt32(digits, 8)
            : 0;
    }

    /// <summary>A space, tab, line end, number sign or backslash.</summary>
    private static string Character(Match escape) =>
        ((char)Convert.ToInt32(escape.Groups[1].Value, 8)).ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"\\([01][0-7]{2})", RegexOptions.NonBacktracking)]
    private static partial Regex Escape();

    private sealed record Mount(
        string Id,
        string Parent,
        long Device,
        string Folder,
        string Type,
        int HiddenFromFiles
    );
}
