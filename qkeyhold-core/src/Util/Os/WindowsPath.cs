using System.Text.RegularExpressions;

namespace QKeyhold.Core.Util.Os;

/// <summary>Follows a path of Windows one name at a time.</summary>
internal static partial class WindowsPath
{
    /// <summary>The most links Windows follows in one path.</summary>
    private const int _mostLinks = 63;

    /// <summary>Tells whether a use of a path would reach a share, without touching one.</summary>
    /// <param name="path">A full path; it need not exist.</param>
    /// <param name="deviceOf">
    /// What a drive letter or volume stands for, as <c>\Device\HarddiskVolume3</c>, and null for nothing.
    /// </param>
    /// <param name="linkOf">
    /// Where a link or junction leads, as it stores that, empty for what is neither, and null for nothing.
    /// </param>
    /// <param name="isName">
    /// Whether a name leads to what it says. Windows drops a dot at the end, for example.
    /// </param>
    /// <returns>True also when nobody can tell. What the functions throw passes through.</returns>
    internal static bool LeadsToShare(
        string path,
        Func<string, string?> deviceOf,
        Func<string, string?> linkOf,
        Func<string, bool> isName
    )
    {
        if (Split(path) is not { } start)
        {
            return true;
        }
        var (drive, names) = start;
        // The names before this one are folders of this computer, and no links.
        var known = 0;
        var isKnownDrive = false;
        var hasMoved = false;
        for (var links = 0; links <= _mostLinks; )
        {
            if (!isKnownDrive)
            {
                var device = deviceOf(drive);
                if (device is null)
                {
                    return false;
                }
                if (Drive().IsMatch(device))
                {
                    isKnownDrive = true;
                }
                // A letter for a folder. A share has no letter there, and other devices are none of ours.
                else if (Split(device) is { } folder)
                {
                    (drive, names) = (folder.Drive, [.. folder.Names, .. names]);
                    links++;
                    hasMoved = true;
                }
                else
                {
                    return true;
                }
                continue;
            }
            if (known == names.Length)
            {
                return false;
            }
            if (!isName(names[known]))
            {
                return true;
            }
            // In this form Windows takes the names as they are.
            var target = linkOf($@"\\?\{drive}\{string.Join('\\', names[..(known + 1)])}");
            if (target is null)
            {
                return false;
            }
            if (target.Length == 0)
            {
                known++;
                continue;
            }
            links++;
            var after = names[(known + 1)..];
            if (!IsRelative(target))
            {
                if (Split(target) is not { } full)
                {
                    return true;
                }
                (drive, names) = (full.Drive, [.. full.Names, .. after]);
                (known, isKnownDrive, hasMoved) = (0, false, true);
                continue;
            }
            // Windows takes out a ".." further on before it follows the name in front, so "isName" refuses it.
            var parts = Names(target);
            var ups = parts.TakeWhile(part => part == "..").Count();
            // Not documented: Windows can count it from the junction, or from the folder that leads to.
            if (ups > 0 && hasMoved)
            {
                return true;
            }
            known = Math.Max(0, known - ups);
            names = [.. names[..known], .. parts[ups..], .. after];
        }
        // The system refuses the path too.
        return false;
    }

    /// <summary>
    /// Takes a path apart; null when it is not on a drive or volume, as a share or a pipe. One of its three
    /// prefixes stands before the paths that links hold.
    /// </summary>
    private static (string Drive, string[] Names)? Split(string path) =>
        Full().Match(path) is { Success: true } match
            ? (match.Groups[1].Value, Names(match.Groups[2].Value))
            : null;

    private static string[] Names(string path) =>
        [.. path.Split('\\').Where(part => part is not ("" or "."))];

    private static bool IsRelative(string target) =>
        !target.StartsWith('\\') && !Full().IsMatch(target);

    [GeneratedRegex(
        @"\A(?:\\\\[?.]\\|\\\?\?\\)?([A-Za-z]:|[Vv]olume\{[0-9A-Fa-f-]{36}\})(?:\\(.*))?\z",
        RegexOptions.NonBacktracking | RegexOptions.Singleline
    )]
    private static partial Regex Full();

    /// <summary>
    /// Drives, and the images and encrypted volumes that two known programs mount. Every other device can be
    /// a share, also one that Windows calls a fixed drive: programs for cloud storage make such ones.
    /// </summary>
    [GeneratedRegex(
        @"\A\\Device\\(HarddiskVolume|CdRom|Floppy|ImDisk|VeraCryptVolume)[0-9A-Z]+\z",
        RegexOptions.NonBacktracking
    )]
    private static partial Regex Drive();
}
