using QKeyhold.Core.IO;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Databases;

/// <summary>
/// One look for the versions of an open database that never took its place. It has one file open and locked
/// at a time, apart from those it reports.
/// </summary>
/// <param name="session">The session.</param>
/// <param name="present">
/// The content of its database file, or null when that is not known. Then nothing is deleted.
/// </param>
internal sealed class UnsavedSearch(DatabaseSession session, IOpenDatabase? present)
{
    /// <summary>The most files one look reads whole.</summary>
    internal const int MostFiles = 50;

    /// <summary>The most bytes of them. The largest database is smaller.</summary>
    internal const long MostBytes = 1 << 30;

    /// <summary>
    /// The most files whose start one look reads, retries included. Those that sessions of this process have
    /// do not count: there are as many as sessions.
    /// </summary>
    internal const int MostStarts = 200;

    /// <summary>How often it asks again for a file that is held, about a second in all.</summary>
    internal const int Rounds = 10;

    /// <summary>Another process that looks too has a file for a moment only.</summary>
    internal static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(100);

    private readonly List<UnsavedVersion> _found = [];
    private readonly List<SkippedVersion> _skipped = [];

    /// <summary>Files another process has. Each counts as one start, however often it is tried.</summary>
    private readonly HashSet<string> _locked = [];

    /// <summary>Those of them that are of the open database. Their start is read once.</summary>
    private readonly HashSet<string> _awaited = [];
    private int _starts;
    private int _files;
    private long _bytes;

    /// <summary>Whether a file went, so that its session can have another one now.</summary>
    private bool _hasMoved;

    private IDatabaseStore Store => session.Services.Store;

    /// <summary>Looks.</summary>
    /// <param name="cancel">Ends the work.</param>
    /// <returns>The receiver disposes it.</returns>
    internal async Task<FoundVersions> RunAsync(CancellationToken cancel)
    {
        try
        {
            if (session.Services.Recovery is { } folder)
            {
                await LookAsync(folder, cancel).ConfigureAwait(false);
            }
            var kept = await Store.FindKeptAsync(session.Reference, cancel).ConfigureAwait(false);
            _skipped.AddRange(kept.Skipped);
            foreach (var each in kept.Versions)
            {
                await JudgeAsync(each, cancel).ConfigureAwait(false);
            }
            return new FoundVersions(
                [.. _found.OrderByDescending(version => version.Written)],
                _skipped
            );
        }
        catch
        {
            _found.ForEach(version => version.Dispose());
            throw;
        }
    }

    /// <summary>Looks through the recovery files, while no other session of this process does.</summary>
    private async Task LookAsync(RecoveryFolder folder, CancellationToken cancel)
    {
        await folder.Turn.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            var seen = new HashSet<string>();
            var files = List(folder, seen);
            for (var round = 0; files.Count > 0; round++)
            {
                if (round > 0)
                {
                    await Task.Delay(Pause, folder.Clock, cancel).ConfigureAwait(false);
                }
                var held = new List<RecoveryOrphan>();
                foreach (var file in files)
                {
                    if (!await TryJudgeAsync(folder, file, cancel).ConfigureAwait(false))
                    {
                        held.Add(file);
                    }
                }
                if (round == Rounds)
                {
                    held.ForEach(file => Skip(file.Written, SkipReason.InUse));
                    break;
                }
                if (_hasMoved)
                {
                    _hasMoved = false;
                    held.AddRange(List(folder, seen));
                }
                files = held;
            }
        }
        finally
        {
            folder.Turn.Release();
        }
    }

    /// <summary>Lists the files that this look has not seen yet.</summary>
    private List<RecoveryOrphan> List(RecoveryFolder folder, HashSet<string> seen)
    {
        var orphans = folder.FindOrphans();
        if (!orphans.IsReadable && !_skipped.Exists(each => each.Written is null))
        {
            _skipped.Add(new SkippedVersion(null, SkipReason.Unreadable));
        }
        return [.. orphans.Files.Concat(orphans.Held).Where(file => seen.Add(file.Id))];
    }

    /// <returns>False when another try can tell more, as while another process has the file.</returns>
    private async Task<bool> TryJudgeAsync(
        RecoveryFolder folder,
        RecoveryOrphan file,
        CancellationToken cancel
    )
    {
        if (folder.IsHeld(file, out var holder))
        {
            return TryJudgeHeld(folder, file, holder, cancel);
        }
#pragma warning disable CA2000 // Disposed below, or by who gets the version.
        var slot = folder.Take(file, out var reason);
#pragma warning restore CA2000
        if (slot is null)
        {
            _hasMoved |= reason is null;
            if (reason is { } why and not SkipReason.InUse)
            {
                Skip(file.Written, why);
            }
            return reason != SkipReason.InUse || TryJudgeLocked(folder, file, cancel);
        }
        slot.Owner = session.State.Identity;
        UnsavedVersion? version = null;
        try
        {
            version = await JudgeAsync(slot, file.Written, cancel).ConfigureAwait(false);
        }
        catch (Exception e) when (e is InvalidDataException || LocalTarget.IsOfDrive(e))
        {
            // One bad file must not hide the others.
            Skip(file.Written, e is InvalidDataException ? SkipReason.Damaged : folder.ReasonOf(e));
        }
        finally
        {
            if (version is null)
            {
                slot.Dispose();
            }
        }
        if (version is not null)
        {
            _found.Add(version);
        }
        return true;
    }

    /// <summary>
    /// Judges a file that another process has by its start, without the lock. Only one of the open database
    /// is worth a wait.
    /// </summary>
    /// <returns>False also when the start cannot be read, or no more may be.</returns>
    private bool TryJudgeLocked(
        RecoveryFolder folder,
        RecoveryOrphan file,
        CancellationToken cancel
    )
    {
        if (_awaited.Contains(file.Id) || (_starts == MostStarts && !_locked.Contains(file.Id)))
        {
            return false;
        }
        if (_locked.Add(file.Id))
        {
            _starts++;
        }
        try
        {
            using var start = folder.OpenStart(file);
            switch (session.Services.Reader.Fits(start, session.State.Key, cancel))
            {
                case KeyFit.Fits:
                    _awaited.Add(file.Id);
                    return false;
                case KeyFit.Damaged:
                    Skip(file.Written, SkipReason.Damaged);
                    return true;
                // Taken by a session of this process since, which the next try sees.
                case var _ when folder.IsHeld(file, out _):
                    return false;
                default:
                    Skip(file.Written, SkipReason.HeldUnknown);
                    return true;
            }
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            _hasMoved |= OsTraits.IsMissing(e);
            return OsTraits.IsMissing(e);
        }
    }

    /// <summary>
    /// Reports a file that another session of this process has, if it is of the open database. It reads the
    /// start only, and the holder can write, remove or release the file at any moment.
    /// </summary>
    /// <returns>
    /// False when another try can tell more. A session that has ended gives its file back soon, and is no
    /// other window.
    /// </returns>
    private bool TryJudgeHeld(
        RecoveryFolder folder,
        RecoveryOrphan file,
        RecoverySlot? holder,
        CancellationToken cancel
    )
    {
        if (holder is null)
        {
            return false;
        }
        if (holder.Owner == session.State.Identity)
        {
            return true;
        }
        try
        {
            if (Store.IsAt(session.Reference, holder) == true)
            {
                return true;
            }
            using var start = holder.OpenStart();
            if (!HasKey(start, file.Written, cancel))
            {
                return true;
            }
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            if (OsTraits.IsMissing(e))
            {
                _hasMoved = true;
                return true;
            }
            if (folder.CanPass(e))
            {
                return false;
            }
            Skip(file.Written, folder.ReasonOf(e));
            return true;
        }
        // Released since, it is gone or can be offered.
        if (!folder.IsHeld(file, out _) || holder.Owner is { HasEnded: true })
        {
            return false;
        }
        Skip(file.Written, SkipReason.OtherSession);
        return true;
    }

    private async Task<UnsavedVersion?> JudgeAsync(
        RecoverySlot slot,
        DateTime written,
        CancellationToken cancel
    )
    {
        // The user can have opened a recovery file as the database.
        var isOwn = Store.IsAt(session.Reference, slot);
        if (isOwn == true || !IsWorthReading(slot.OpenStart, written, cancel))
        {
            return null;
        }
        using var content = await slot.ReadAsync(cancel).ConfigureAwait(false);
        using var database = Open(content, written, cancel);
        if (database is null)
        {
            return null;
        }
        using var held = session.State.Hold(database);
        var note = RecoveryNote.Take(Store, database, session.State);
        if (
            isOwn == false
            && present?.HasSameContent(database, cancel) == true
            && await IsInPlaceAsync(cancel).ConfigureAwait(false)
            && UnsavedVersions.Remove(slot)
        )
        {
            return null;
        }
        return new UnsavedVersion(
            note?.Written ?? slot.Written,
            slot,
            null,
            note?.Place?.Database,
            note?.Place is (_, var stamp) && session.State.Stamp!.HasSameContent(stamp)
        );
    }

    private async Task JudgeAsync(KeptVersion kept, CancellationToken cancel)
    {
        try
        {
            if (!IsWorthReading(() => Store.OpenStart(kept.Database), kept.Written, cancel))
            {
                return;
            }
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            // As the open below would say.
            Skip(
                kept.Written,
                e is UnauthorizedAccessException ? SkipReason.NoAccess : SkipReason.Unreadable
            );
            return;
        }
        var loaded = await Store.OpenAsync(kept.Database, cancel).ConfigureAwait(false);
        if (loaded is not LoadResult.Loaded(var content, var stamp))
        {
            switch (((LoadResult.Failed)loaded).Error)
            {
                case LoadError.Missing:
                    break;
                case LoadError.Busy:
                    Skip(kept.Written, SkipReason.InUse);
                    break;
                case LoadError.NoAccess:
                    Skip(kept.Written, SkipReason.NoAccess);
                    break;
                default:
                    Skip(kept.Written, SkipReason.Unreadable);
                    break;
            }
            return;
        }
        using (content)
        {
            using var database = Open(content, kept.Written, cancel);
            if (database is null)
            {
                return;
            }
            using var held = session.State.Hold(database);
            if (
                !(
                    present?.HasSameContent(database, cancel) == true
                    && await Store
                        .DeleteKeptAsync(
                            (kept.Database, stamp),
                            session.Reference,
                            session.State.Stamp,
                            cancel
                        )
                        .ConfigureAwait(false)
                )
            )
            {
                _found.Add(
                    new UnsavedVersion(kept.Written, null, (kept.Database, stamp), null, false)
                );
            }
        }
    }

    /// <summary>
    /// Reads the start of a file, so that those of other databases, and what anybody can put there, cost
    /// little.
    /// </summary>
    private bool IsWorthReading(Func<Stream> open, DateTime written, CancellationToken cancel)
    {
        if (_starts == MostStarts)
        {
            Skip(written, SkipReason.TooMany);
            return false;
        }
        _starts++;
        using var start = open();
        if (!HasKey(start, written, cancel))
        {
            return false;
        }
        if (_files == MostFiles || _bytes + start.Length > MostBytes)
        {
            Skip(written, SkipReason.TooMany);
            return false;
        }
        _files++;
        _bytes += start.Length;
        return true;
    }

    /// <summary>Tells whether a file belongs to the open database, by its start.</summary>
    private bool HasKey(Stream start, DateTime written, CancellationToken cancel)
    {
        var fit = session.Services.Reader.Fits(start, session.State.Key, cancel);
        if (fit == KeyFit.Damaged)
        {
            Skip(written, SkipReason.Damaged);
        }
        return fit == KeyFit.Fits;
    }

    /// <summary>Opens a file whose start has the key of the session; null when the rest is damaged.</summary>
    private IOpenDatabase? Open(SteadyContent content, DateTime written, CancellationToken cancel)
    {
        using var file = content.OpenRead();
        var result = session.Services.Reader.Open(file, session.State.Key, cancel);
        if (result is not OpenResult.Opened(var database, var key))
        {
            Skip(
                written,
                result is OpenResult.Refused(DatabaseError.NotEnoughMemory)
                    ? SkipReason.Unreadable
                    : SkipReason.Damaged
            );
            return null;
        }
        key.Dispose();
        return database;
    }

    /// <summary>Whether the database still has the version that was compared.</summary>
    private async Task<bool> IsInPlaceAsync(CancellationToken cancel) =>
        await Store
            .LookAsync(session.Reference, [session.State.Stamp!], cancel)
            .ConfigureAwait(false) is VersionResult.Found;

    private void Skip(DateTime written, SkipReason reason) =>
        _skipped.Add(new SkippedVersion(written, reason));
}
