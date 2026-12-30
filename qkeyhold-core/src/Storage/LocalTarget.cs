using QKeyhold.Core.IO;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Storage;

/// <summary>What a look at the file of a database found.</summary>
internal enum LookResult
{
    /// <summary>The file has the version the save is based on.</summary>
    Old,

    /// <summary>It has the version the save has written.</summary>
    New,

    /// <summary>It has another one.</summary>
    Other,

    /// <summary>The folder is there, and has no such file.</summary>
    Missing,

    /// <summary>The folder is not there, as when its drive was pulled out.</summary>
    Away,

    /// <summary>The file cannot be read, or does not come to rest.</summary>
    Unreadable,
}

/// <summary>The file a save replaces. Links are followed once, at the start.</summary>
internal sealed class LocalTarget
{
    /// <summary>How long a look tries again while a program holds or changes the file.</summary>
    internal static readonly TimeSpan Limit = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(50);

    private readonly string _link;
    private readonly SteadyFile _file;
    private readonly OsTraits _os;
    private readonly TimeProvider _clock;

    /// <summary>Follows the links, once for what is compared and what is replaced.</summary>
    /// <param name="path">The full path the user chose.</param>
    /// <param name="longest">The most bytes of a database.</param>
    /// <param name="os">Tells how to share the file.</param>
    /// <param name="clock">Tells when a look stops trying.</param>
    /// <exception cref="IOException">The path has too many links.</exception>
    internal LocalTarget(string path, int longest, OsTraits os, TimeProvider clock)
    {
        _link = path;
        _os = os;
        _clock = clock;
        Path = SafePath.FollowLinks(path);
        RealPath = os.RealPath(Path);
        FolderId = os.FolderId(Folder);
        _file = new SteadyFile(Path, longest, os);
    }

    /// <summary>The full path of the file itself.</summary>
    internal string Path { get; }

    /// <summary>The same as the system spells it, which names the backups and the lock.</summary>
    internal string RealPath { get; }

    /// <summary>Its folder.</summary>
    internal string Folder => System.IO.Path.GetDirectoryName(Path)!;

    /// <summary>What <see cref="OsTraits.FolderId"/> said at the start.</summary>
    internal string? FolderId { get; }

    /// <summary>What a drive, a network or missing rights cause; everything else is a defect.</summary>
    /// <param name="failure">What an operation threw.</param>
    internal static bool IsOfDrive(Exception failure) =>
        failure is IOException or UnauthorizedAccessException;

    /// <summary>Tells whether two paths lead to one file, by its number on the drive if it has one.</summary>
    /// <param name="one">A full path; links are followed.</param>
    /// <param name="two">Another one.</param>
    /// <param name="os">Tells the numbers.</param>
    /// <returns>Null when nobody can tell: the paths differ, and the drive has no numbers.</returns>
    /// <exception cref="IOException">A path has a circle of links.</exception>
    internal static bool? IsSameFile(string one, string two, OsTraits os)
    {
        (one, two) = (SafePath.FollowLinks(one), SafePath.FollowLinks(two));
        if (os.RealPath(one) == os.RealPath(two))
        {
            return true;
        }
        return (os.FileId(one), os.FileId(two)) switch
        {
            (null, _) or (_, null) => false,
            ({ Length: > 0 } first, { Length: > 0 } second) => first == second,
            _ => null,
        };
    }

    /// <summary>Whether a folder is the one it was.</summary>
    /// <param name="folder">The full path.</param>
    /// <param name="id">What <see cref="OsTraits.FolderId"/> said then.</param>
    /// <param name="os">Asks again.</param>
    internal static bool IsThere(string folder, string? id, OsTraits os) =>
        id is not null && os.FolderId(folder) == id;

    /// <summary>
    /// Whether the folder is there and has no such file. <see cref="File.Exists"/> gives the same answer
    /// for one that cannot be reached.
    /// </summary>
    /// <param name="file">The full path of a file in the folder.</param>
    internal bool IsGone(string file)
    {
        var wasThere = HasFolder();
        try
        {
            _os.OpenExisting(file, FileAccess.Read, _os.Reader).Dispose();
            return false;
        }
        catch (Exception e) when (IsOfDrive(e))
        {
            return OsTraits.IsMissing(e) && wasThere && HasFolder();
        }
    }

    /// <summary>Tells quickly whether the file has the length and time it was read with.</summary>
    /// <param name="content">What was read.</param>
    /// <exception cref="IOException">It is missing or cannot be reached.</exception>
    internal bool IsUnchanged(SteadyContent content) => _file.IsUnchanged(content);

    /// <summary>
    /// Whether the folder is the one of the start. Asked before and after a file was not found: the drive
    /// can come back in between.
    /// </summary>
    internal bool HasFolder() => IsThere(Folder, FolderId, _os);

    /// <summary>Reads the file and tells which version it has.</summary>
    /// <param name="old">The version the save is based on, or null when it makes a new file.</param>
    /// <param name="written">The version it has written, or null before a move was tried.</param>
    /// <param name="cancel">Ends the work.</param>
    /// <returns>The content only with <see cref="LookResult.Old"/>; the receiver disposes it.</returns>
    internal async Task<(LookResult Result, SteadyContent? Content)> LookAsync(
        FileStamp? old,
        FileStamp? written,
        CancellationToken cancel
    )
    {
        var start = _clock.GetTimestamp();
        while (true)
        {
            var wasThere = HasFolder();
            SteadyContent? content = null;
            try
            {
                // A link can lead to another file since, or be gone with the drive.
                if (SafePath.FollowLinks(_link) != Path)
                {
                    return (Unless(LookResult.Other), null);
                }
                content = await _file.ReadOnceAsync(cancel).ConfigureAwait(false);
                var stamp = content.Stamp(cancel);
                if (written is not null && stamp.HasSameContent(written))
                {
                    return (LookResult.New, null);
                }
                if (old is null || !stamp.HasSameContent(old))
                {
                    return (Unless(LookResult.Other), null);
                }
                // The hash takes a while for a large file. A program that sets only the time makes no new
                // version, but only another look tells. After a move the question is which version is in
                // place, and the content answers it.
                if (written is not null || _file.IsUnchanged(content))
                {
                    var result = content;
                    content = null;
                    return (LookResult.Old, result);
                }
            }
            catch (Exception e) when (e is InvalidDataException or NotAFileException)
            {
                // Longer than any database, or none.
                return (Unless(LookResult.Other), null);
            }
            catch (Exception e) when (IsOfDrive(e))
            {
                if (OsTraits.IsMissing(e))
                {
                    return (Unless(LookResult.Missing), null);
                }
                if (e is not FileBusyException && !_os.CanBeHeld(e))
                {
                    return (LookResult.Unreadable, null);
                }
            }
            finally
            {
                content?.Dispose();
            }
            if (_clock.GetElapsedTime(start) >= Limit)
            {
                return (LookResult.Unreadable, null);
            }
            await Task.Delay(_pause, cancel).ConfigureAwait(false);

            // A drive that goes away gives any error, and half a file as well.
            LookResult Unless(LookResult found) =>
                wasThere && HasFolder() ? found : LookResult.Away;
        }
    }
}
