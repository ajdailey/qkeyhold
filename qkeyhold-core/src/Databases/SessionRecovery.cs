using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Databases;

/// <summary>
/// The recovery files of a session: one, or one for each key while it is not known which is valid. They are
/// due while the session has edits that no checked file has, and go once one has them.
/// </summary>
/// <remarks>
/// A file is current when its record matches the present revision, key and version, and the drive still has
/// it as it was written. Writes and removals take turns, and each turn ends with the question which files are
/// needless, because a save can end meanwhile.
/// </remarks>
/// <param name="services">Write the files.</param>
/// <param name="reference">The place of the database, for the note in a file.</param>
/// <param name="state">The database and its key.</param>
internal sealed class SessionRecovery(
    DatabaseServices services,
    DatabaseReference reference,
    SessionState state
) : IDisposable
{
    /// <summary>What to wait before another try while an edit runs.</summary>
    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(10);

    /// <summary>Guards the fields below. Nobody asks a drive with it.</summary>
    private readonly Lock _gate = new();

    /// <summary>Changed only by who has the turn.</summary>
    private readonly List<RecoveryFile> _files = [];

    /// <summary>The latest revision that a checked file has, or that the user gave up.</summary>
    private long _safe = -1;

    /// <summary>Whether something works with the files.</summary>
    private bool _isBusy;
    private bool _isDisposed;

    private RecoveryFolder? Folder => services.Recovery;

    private TimeProvider Clock => Folder?.Clock ?? TimeProvider.System;

    /// <summary>Whether edits exist that no checked file has.</summary>
    internal bool IsDue
    {
        get
        {
            lock (_gate)
            {
                return state.HasUnsavedChanges && state.Database.Revision > _safe;
            }
        }
    }

    /// <summary>Takes over the file this session was recovered from.</summary>
    internal void Adopt(RecoverySlot slot)
    {
        slot.Owner = state.Identity;
        lock (_gate)
        {
            _files.Add(new RecoveryFile(slot, state.Database.Revision, state.Targets[0]));
        }
    }

    /// <summary>
    /// Writes the files that are due and do not have the present state yet. An edit waits only while the
    /// database is copied.
    /// </summary>
    /// <param name="cancel">Ends the work; an earlier file stays then.</param>
    internal RecoveryResult Write(CancellationToken cancel)
    {
        if (!TryTurn())
        {
            return state.IsClosed ? RecoveryResult.Ended : RecoveryResult.Busy;
        }
        try
        {
            return WriteInTurn(cancel);
        }
        finally
        {
            EndTurn();
        }
    }

    /// <summary>
    /// The same for the end of the session and after a change of the key: it waits for an edit and for another
    /// write, which can still have the old key.
    /// </summary>
    /// <param name="cancel">Ends the work.</param>
    internal async Task<RecoveryResult> WriteSurelyAsync(CancellationToken cancel)
    {
        try
        {
            while (true)
            {
                if (Write(cancel) is not RecoveryResult.Busy and var result)
                {
                    return result;
                }
                await Task.Delay(_pause, Clock, cancel).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The result tells the caller, whose limit it was.
            return RecoveryResult.Ended;
        }
    }

    /// <summary>Tells what the drive has of the edits now, after the end of the session.</summary>
    /// <param name="last">What the last write said.</param>
    internal LockResult Outcome(RecoveryResult last)
    {
        var (targets, revision) = (state.Targets, state.Database.Revision);
        var files = Files().Where(file => file.Slot.IsInPlace).ToList();
        // Asked last: a save that ends meanwhile notes its edits, then removes the files.
        if (!IsDue)
        {
            return new LockResult.Complete();
        }
        if (targets.All(target => files.Exists(file => file.IsOf(target, revision))))
        {
            return new LockResult.Kept();
        }
        var reason = last is RecoveryResult.Written or RecoveryResult.NotNeeded
            ? RecoveryResult.Failed
            : last;
        var opens = files.Where(file => targets.Any(target => target.Key == file.Target.Key));
        return opens.MaxBy(file => file.Revision) is { } part
            ? new LockResult.KeptInPart(part.Slot.Written, reason)
            : new LockResult.Lost(reason);
    }

    /// <summary>Notes that a checked file has a revision, and removes the files for which that is enough.</summary>
    /// <param name="revision">The revision.</param>
    internal void NoteSafe(long revision)
    {
        lock (_gate)
        {
            _safe = Math.Max(_safe, revision);
        }
        Tidy();
    }

    /// <summary>Removes the needless files, such as those with a key that never became valid.</summary>
    internal void Tidy()
    {
        // Otherwise the end of the running turn does it.
        if (TryTurn())
        {
            EndTurn();
        }
    }

    /// <summary>Removes the files after the user gave up the edits and the session was cleared.</summary>
    /// <param name="cancel">Ends the wait for a write that hangs in the drive.</param>
    /// <returns>Whether they are gone.</returns>
    internal async Task<bool> DiscardAsync(CancellationToken cancel)
    {
        lock (_gate)
        {
            _safe = long.MaxValue;
        }
        try
        {
            while (!TryTurn())
            {
                await Task.Delay(_pause, Clock, cancel).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The end of that write removes them, if it comes.
            return false;
        }
        EndTurn();
        return Files().Count == 0;
    }

    /// <summary>Gives up the files, which stay unless they are needless. A running turn does that at its end.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _isDisposed = true;
            if (_isBusy)
            {
                return;
            }
        }
        Release();
    }

    private RecoveryResult WriteInTurn(CancellationToken cancel)
    {
        if (!IsDue)
        {
            return RecoveryResult.NotNeeded;
        }
        if (Folder is null)
        {
            return RecoveryResult.Off;
        }
        if (cancel.IsCancellationRequested || state.IsClosed)
        {
            return RecoveryResult.Ended;
        }
        var result = RecoveryResult.NotNeeded;
        foreach (var target in state.Targets)
        {
            var revision = state.Database.Revision;
            if (_files.Exists(file => file.IsOf(target, revision) && file.Slot.IsInPlace))
            {
                continue;
            }
            result = Write(Folder, target, cancel);
            if (result != RecoveryResult.Written)
            {
                return result;
            }
        }
        return result;
    }

    /// <summary>Writes the file with one key.</summary>
    private RecoveryResult Write(
        RecoveryFolder folder,
        SessionTarget target,
        CancellationToken cancel
    )
    {
        using var ends = CancellationTokenSource.CreateLinkedTokenSource(cancel, state.Closed);
        try
        {
            using var copy = state.Copy(
                target,
                RecoveryNote.Text(services.Store, reference, target.Stamp, Clock.GetUtcNow())
            );
            if (copy is null)
            {
                return RecoveryResult.Busy;
            }
            var place = Place(folder, target);
            var written = place.Slot.Write(
                stream =>
                {
                    // The file is ours alone, so the user need not agree to a newer version.
                    var result = services.Writer.Write(copy, stream, target.Key, true, ends.Token);
                    if (result is WriteResult.Refused(var error))
                    {
                        throw new RefusedException(error);
                    }
                    // Whoever gave the edits up meanwhile gets no file. The other token learns of it later.
                    state.Closed.ThrowIfCancellationRequested();
                },
                ends.Token
            );
            lock (_gate)
            {
                if (written == place.Slot)
                {
                    _files.Remove(place);
                }
                _files.Add(new RecoveryFile(written, copy.Revision, target));
            }
            return RecoveryResult.Written;
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
        {
            if (cancel.IsCancellationRequested || state.IsClosed)
            {
                return RecoveryResult.Ended;
            }
            // A change of the key has cleared the old one.
            return RecoveryResult.Busy;
        }
        catch (RefusedException e)
        {
            return e.Error == WriteError.Closed ? RecoveryResult.Ended : RecoveryResult.Refused;
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or OutOfMemoryException)
        {
            // The first is what .NET throws when the system limits the size of a file. A lock goes on after
            // either.
            return RecoveryResult.Failed;
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            return folder.IsDiskFull(e) ? RecoveryResult.DiskFull : RecoveryResult.Failed;
        }
    }

    /// <summary>
    /// The file to replace: the one with the same key, else one with a key that is out, else a new one. One
    /// that somebody else has replaced or taken stays, and is found at the next unlock.
    /// </summary>
    private RecoveryFile Place(RecoveryFolder folder, SessionTarget target)
    {
        foreach (var lost in _files.Where(file => !file.Slot.CanReplace).ToList())
        {
            Forget(lost);
        }
        var keys = state.Targets.Select(each => each.Key).ToList();
        // The last, as an earlier one can be held by a program.
        var place = _files.FindLast(file => file.Target.Key == target.Key)
            ?? _files.Find(file => !keys.Contains(file.Target.Key));
        if (place is null)
        {
#pragma warning disable CA2000 // This object disposes it.
            place = new RecoveryFile(folder.Claim(), -1, target);
#pragma warning restore CA2000
            // Before it has a file, or a look of this session could take it for that of another.
            place.Slot.Owner = state.Identity;
            lock (_gate)
            {
                _files.Add(place);
            }
        }
        return place;
    }

    private void Forget(RecoveryFile file)
    {
        lock (_gate)
        {
            _files.Remove(file);
        }
        file.Slot.Dispose();
    }

    private List<RecoveryFile> Files()
    {
        lock (_gate)
        {
            return [.. _files];
        }
    }

    private bool TryTurn()
    {
        lock (_gate)
        {
            if (_isBusy || _isDisposed)
            {
                return false;
            }
            _isBusy = true;
            return true;
        }
    }

    /// <summary>Removes the needless files, then lets others work with them.</summary>
    private void EndTurn()
    {
        while (true)
        {
            long safe;
            lock (_gate)
            {
                safe = _safe;
            }
            foreach (var file in Needless(safe))
            {
                // One that stays is tried again by the next turn. A later session finds it to be the same as
                // the database.
                if (file.TryRemove())
                {
                    Forget(file);
                }
            }
            lock (_gate)
            {
                if (safe != _safe)
                {
                    continue;
                }
                _isBusy = false;
                if (!_isDisposed)
                {
                    return;
                }
            }
            Release();
            return;
        }
    }

    /// <summary>
    /// The files whose edits a checked file has, and every other one once the present edits are in files with
    /// each key.
    /// </summary>
    private List<RecoveryFile> Needless(long safe)
    {
        var (targets, revision) = (state.Targets, state.Database.Revision);
        var files = Files();
        var isCovered = targets.All(target =>
            files.Exists(file => file.IsOf(target, revision) && file.Slot.IsInPlace)
        );
        return
        [
            .. files.Where(file =>
                file.Revision <= safe
                || (isCovered && !targets.Any(target => file.IsOf(target, revision)))
            ),
        ];
    }

    private void Release()
    {
        foreach (var file in Files())
        {
            file.Slot.Dispose();
        }
    }

    /// <summary>What one file has.</summary>
    /// <param name="Slot">Its place, which knows the file on the drive.</param>
    /// <param name="Revision">The revision of the database.</param>
    /// <param name="Target">Its key, and the version in its note.</param>
    private sealed record RecoveryFile(RecoverySlot Slot, long Revision, SessionTarget Target)
    {
        internal bool IsOf(SessionTarget target, long revision) =>
            Revision == revision && Target == target;

        /// <summary>Deletes it; false when it stays or is another one now.</summary>
        internal bool TryRemove()
        {
            try
            {
                return Slot.Remove();
            }
            catch (Exception e) when (LocalTarget.IsOfDrive(e))
            {
                // The caller decides who hears of it.
                return false;
            }
        }
    }

    private sealed class RefusedException(WriteError error) : Exception
    {
        internal WriteError Error { get; } = error;
    }
}
