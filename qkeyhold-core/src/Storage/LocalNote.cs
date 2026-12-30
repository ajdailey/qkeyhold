using System.Globalization;
using System.Text;
using QKeyhold.Core.IO;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Storage;

/// <summary>
/// The place and version of a file as text of five lines: length, time, hash, whether the path starts at the
/// drive the program is carried on, and the path. The path is last, as it can hold a line end.
/// </summary>
internal static class LocalNote
{
    private const string OnDrive = "drive";
    private const string Full = "full";

    internal static byte[] Write(string path, FileStamp stamp, DatabaseBackups backups, OsTraits os)
    {
        // Only a portable program asks the drive, which can be slow to answer. Another system can read the
        // text, and its separator differs.
        var carried = backups.Drive() is null
            ? null
            : backups.OnDrive(os.RealPath(path))?.Replace(Path.DirectorySeparatorChar, '/');
        return Encoding.UTF8.GetBytes(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{stamp.Length}\n{stamp.Written.Ticks}\n{stamp.Sha256}\n{(carried is null ? Full : OnDrive)}\n{carried ?? path}"
            )
        );
    }

    /// <summary>Reads it; null when it is none or its drive is not known.</summary>
    internal static (string Path, FileStamp Stamp)? Read(
        ReadOnlySpan<byte> text,
        DatabaseBackups backups,
        OsTraits os
    )
    {
        var lines = Encoding.UTF8.GetString(text).Split('\n', 5);
        if (
            lines
                is not [
                    var length,
                    var time,
                    { Length: 64 } hash,
                    OnDrive
                    or Full,
                    { Length: > 0 } path,
                ]
            || !long.TryParse(length, CultureInfo.InvariantCulture, out var bytes)
            || !long.TryParse(time, CultureInfo.InvariantCulture, out var ticks)
            || ticks < 0
            || ticks > DateTime.MaxValue.Ticks
        )
        {
            return null;
        }
        if (lines[3] == OnDrive)
        {
            if (backups.Drive() is not { } drive || Path.IsPathRooted(path))
            {
                return null;
            }
            path = Path.GetFullPath(path, drive);
            if (os.DriveOf(path) != drive)
            {
                // It leads out by "..".
                return null;
            }
        }
        return Path.IsPathFullyQualified(path)
            ? (path, new FileStamp(bytes, new DateTime(ticks, DateTimeKind.Utc), hash))
            : null;
    }
}
