using QKeyhold.Core.IO;
using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Databases;

/// <summary>
/// Saves the database of a session and keeps track of the version it is based on. It is used by the one
/// operation that runs.
/// </summary>
/// <param name="services">What the session works with.</param>
/// <param name="reference">The place of the database.</param>
/// <param name="state">The database and its key.</param>
/// <param name="recovery">Learns which edits a checked file has.</param>
internal sealed class SessionSaver(
    DatabaseServices services,
    DatabaseReference reference,
    SessionState state,
    SessionRecovery recovery
)
{
    /// <summary>The files that saves of this session left beside the database.</summary>
    private readonly List<(DatabaseReference Database, DatabaseStamp Stamp)> _left = [];

    internal static SaveResult.Failed Closed { get; } = new(SaveError.Refused, WriteError.Closed);

    /// <summary>The database for one save with the present key.</summary>
    internal SessionContent Content(bool convertsOldVersion) =>
        Content(state.Key, null, null, convertsOldVersion);

    /// <summary>The database for one save.</summary>
    internal SessionContent Content(
        DerivedKey key,
        DatabaseCredentials? credentials,
        SteadyFile? keyFile,
        bool convertsOldVersion
    ) => new(services, state.Database, key, credentials, keyFile, convertsOldVersion, state.Closed);

    /// <param name="content">What to save.</param>
    /// <param name="keyChanged">The time of the last change of the key before this save.</param>
    /// <param name="cancel">Ends the work until the move.</param>
    internal async Task<SaveResult> SaveAsync(
        SessionContent content,
        DateTime? keyChanged,
        CancellationToken cancel
    )
    {
        var result = await StoreAsync(reference, content, state.Stamp, cancel)
            .ConfigureAwait(false);
        switch (result)
        {
            case SaveResult.Saved(var stamp):
                await AcceptAsync(content.Version(stamp, keyChanged)).ConfigureAwait(false);
                break;
            case SaveResult.Unknown(var stamp, var kept):
                state.Leave(content.Version(stamp, keyChanged) with { Kept = kept });
                if (kept is not null)
                {
                    _left.Add((kept, stamp));
                }
                break;
            case SaveResult.KeptAside(var kept, var stamp):
                _left.Add((kept, stamp));
                break;
        }
        return result;
    }

    /// <summary>Writes the database to a new place. The version of the session stays.</summary>
    internal async Task<SaveResult> CopyAsync(
        DatabaseReference target,
        SessionContent content,
        CancellationToken cancel
    )
    {
        var result = await StoreAsync(target, content, null, cancel).ConfigureAwait(false);
        if (result is SaveResult.Saved(var stamp))
        {
            recovery.NoteSafe(content.Version(stamp, null).Revision);
        }
        return result;
    }

    /// <summary>Looks which version the file has after a save that left it open.</summary>
    /// <param name="goesOn">
    /// Whether an operation follows, which needs no result once the state is known.
    /// </param>
    /// <param name="cancel">Ends the work.</param>
    /// <returns>Null when nothing is open.</returns>
    internal async Task<SaveResult?> SettleAsync(bool goesOn, CancellationToken cancel)
    {
        if (state.Unsettled is not { } open)
        {
            return null;
        }
        // Only a file with a version before it leaves a save open that a session goes on from.
        var look = await services
            .Store.LookAsync(reference, [open.Stamp, state.Stamp!], cancel)
            .ConfigureAwait(false);
        SaveResult? result;
        switch (look)
        {
            case VersionResult.Found(0):
                await AcceptAsync(open).ConfigureAwait(false);
                result = new SaveResult.Saved(open.Stamp);
                break;
            case VersionResult.Found:
                state.Drop(open);
                result = new SaveResult.Failed(SaveError.Failed);
                break;
            case VersionResult.Other(var isMissing):
                return new SaveResult.Changed(isMissing);
            default:
                return new SaveResult.Unknown(open.Stamp, open.Kept);
        }
        // One key is out, and its file goes once the other has every edit.
        await recovery.WriteSurelyAsync(cancel).ConfigureAwait(false);
        return goesOn ? null : result;
    }

    /// <summary>Whether an operation ended because the session did, and not by the caller.</summary>
    internal bool IsEnd(Exception e, CancellationToken cancel) =>
        state.IsClosed
        && (
            e is ObjectDisposedException
            || (e is OperationCanceledException && !cancel.IsCancellationRequested)
        );

    /// <summary>
    /// Goes on from a version that is in place, and removes the files whose content it has. A file that
    /// stays is offered at the next unlock.
    /// </summary>
    private async Task AcceptAsync(SessionVersion version)
    {
        state.Accept(version);
        recovery.NoteSafe(version.Revision);
        // Not by the token of the caller: the save is done.
        for (var i = _left.Count - 1; i >= 0; i--)
        {
            if (
                await services
                    .Store.DeleteKeptAsync(
                        _left[i],
                        reference,
                        version.Stamp,
                        CancellationToken.None
                    )
                    .ConfigureAwait(false)
            )
            {
                _left.RemoveAt(i);
            }
        }
    }

    private async Task<SaveResult> StoreAsync(
        DatabaseReference target,
        SessionContent content,
        DatabaseStamp? basedOn,
        CancellationToken cancel
    )
    {
        try
        {
            return await services
                .Store.SaveAsync(target, content, basedOn, cancel)
                .ConfigureAwait(false);
        }
        catch (Exception e) when (IsEnd(e, cancel))
        {
            // Who ended the session knows.
            return Closed;
        }
    }
}
