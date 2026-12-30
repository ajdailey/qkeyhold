using Microsoft.Extensions.Logging;
using QKeyhold.Core.IO;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Storage;

/// <summary>
/// The versions that saves left beside a database. It works only while it has the turn of the database: no
/// session of this account is between the two last steps of a save then.
/// </summary>
/// <param name="store">Compares versions.</param>
/// <param name="backups">Gives the turn.</param>
/// <param name="os">Deletes files.</param>
/// <param name="log">Receives what could not be done, without a path.</param>
/// <param name="clock">Tells the age of a file and when to stop trying.</param>
internal sealed class LocalKept(
    LocalStore store,
    DatabaseBackups backups,
    OsTraits os,
    ILogger log,
    TimeProvider clock
)
{
    /// <summary>
    /// A younger file can belong to a save on another computer, whose sessions the turn does not see. That
    /// save needs the file for seconds; the rest is for clocks that differ.
    /// </summary>
    internal static readonly TimeSpan Young = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(50);

    internal async Task<KeptVersions> FindAsync(string path, CancellationToken cancel)
    {
        try
        {
            var target = SafePath.FollowLinks(path);
            var folder = Path.GetDirectoryName(target)!;
            var files = TemporaryFile.FindKept(folder);
            if (files.Count == 0)
            {
                // The usual case, without a lock and its folder.
                return new([], []);
            }
            var (turn, reason) = await TurnAsync(target, cancel).ConfigureAwait(false);
            if (turn is null)
            {
                return new([], [.. files.Select(file => new SkippedVersion(file.Written, reason))]);
            }
            using (turn)
            {
                var now = clock.GetUtcNow().UtcDateTime;
                var found = TemporaryFile
                    .FindKept(folder)
                    // Without numbers their names tell them apart: they are in one folder.
                    .Where(file => LocalTarget.IsSameFile(file.Path, target, os) != true)
                    .ToLookup(file => (now - file.Written).Duration() >= Young);
                return new(
                    [
                        .. found[true]
                            .Select(file => new KeptVersion(
                                LocalStore.ReferenceOf(file.Path),
                                file.Written
                            )),
                    ],
                    [
                        .. found[false]
                            .Select(file => new SkippedVersion(file.Written, SkipReason.TooNew)),
                    ]
                );
            }
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            log.LogWarning("Kept versions cannot be looked for: {Reason}", e.GetType().Name);
            return new([], [new SkippedVersion(null, SkipReason.Unreadable)]);
        }
    }

    /// <summary>
    /// The database is read last, so that nothing was done since the look that allows the deletion.
    /// </summary>
    internal async Task<bool> DeleteAsync(
        (string Path, DatabaseStamp Stamp) kept,
        (string Path, DatabaseStamp? Holder) database,
        CancellationToken cancel
    )
    {
        try
        {
            var target = SafePath.FollowLinks(database.Path);
            if (
                LocalTarget.IsSameFile(kept.Path, target, os) == true
                || !TemporaryFile.IsKept(Path.GetFileName(kept.Path))
                || Path.GetDirectoryName(kept.Path) != Path.GetDirectoryName(target)
            )
            {
                return false;
            }
            var (turn, _) = await TurnAsync(target, cancel).ConfigureAwait(false);
            using var held = turn;
            if (turn is null)
            {
                return false;
            }
            var version = await LookAsync(kept.Path, kept.Stamp, cancel).ConfigureAwait(false);
            if (version is VersionResult.Other(IsMissing: true))
            {
                return true;
            }
            if (
                version is not VersionResult.Found
                || (
                    database.Holder is { } holder
                    && await LookAsync(database.Path, holder, cancel).ConfigureAwait(false)
                        is not VersionResult.Found
                )
            )
            {
                return false;
            }
            os.DeleteFile(kept.Path, OsTraits.Patience);
            return true;
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            log.LogWarning("A kept version stays: {Reason}", e.GetType().Name);
            return false;
        }
    }

    private Task<VersionResult> LookAsync(
        string path,
        DatabaseStamp version,
        CancellationToken cancel
    ) => store.LookAsync(LocalStore.ReferenceOf(path), [version], cancel);

    /// <summary>Null, with the reason, when another session keeps the turn or there can be none.</summary>
    private async Task<(FileStream? Turn, SkipReason Reason)> TurnAsync(
        string target,
        CancellationToken cancel
    )
    {
        var path = os.RealPath(target);
        for (var start = clock.GetTimestamp(); ; )
        {
            try
            {
                return (backups.Lock(path), default);
            }
            catch (Exception e)
                when (LocalTarget.IsOfDrive(e)
                    && (!os.CanBeHeld(e) || clock.GetElapsedTime(start) >= OsTraits.Patience)
                )
            {
                // The files stay, and the next unlock looks again.
                return (
                    null,
                    e is UnauthorizedAccessException ? SkipReason.NoAccess
                    : os.CanBeHeld(e) ? SkipReason.InUse
                    : SkipReason.Unreadable
                );
            }
            catch (Exception e) when (LocalTarget.IsOfDrive(e))
            {
                // Held; the next try follows.
            }
            await Task.Delay(_pause, cancel).ConfigureAwait(false);
        }
    }
}
