using QKeyhold.Core.IO;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Storage;

/// <summary>
/// The last part of a save: gives the new version the rights of the old one and moves it into its place.
/// It also says what may be deleted afterwards.
/// </summary>
/// <remarks>
/// A drive on the network can report a failure for a move it made, or make it later. So once a move was
/// tried, each look compares with the old and the new version. Every file stays by default: only what the
/// last look read allows a deletion, and each copy of the rights and each move makes that void.
/// </remarks>
/// <param name="target">The file that is replaced.</param>
/// <param name="temporary">The file with the new version.</param>
/// <param name="basedOn">The version to replace, or null for a new file.</param>
/// <param name="written">The new version.</param>
/// <param name="os">Moves files.</param>
/// <param name="clock">Tells when to stop trying.</param>
/// <param name="step">Runs after each step; null in the program.</param>
/// <param name="cancel">Ends it. Once a move was tried, a last look gives the result.</param>
/// <param name="end">Ends the looks that no cancel ends, some time after it.</param>
internal sealed class LocalMove(
    LocalTarget target,
    string temporary,
    FileStamp? basedOn,
    FileStamp written,
    OsTraits os,
    TimeProvider clock,
    Action<SaveStep>? step,
    CancellationToken cancel,
    CancellationToken end
)
{
    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(50);

    /// <summary>What the last look found, or null when something was done since.</summary>
    private LookResult? _seen;

    /// <summary>
    /// Whether the file still had the length and time of the content after that look: a drive can make a
    /// move late, while the look computes the hash.
    /// </summary>
    private bool _isAtRest;

    /// <summary>What the last move threw.</summary>
    private Exception? _failure;

    /// <summary>Why the last try ended without a move.</summary>
    private SaveError _reason;
    private int _moves;

    /// <summary>The state the save starts from.</summary>
    private LookResult Before => basedOn is null ? LookResult.Missing : LookResult.Old;

    /// <summary>The file with the new version, unless it is in place.</summary>
    internal string File { get; private set; } = temporary;

    /// <summary>Whether the file with the new version may be deleted.</summary>
    internal bool FreesNew => _moves == 0 || _seen == LookResult.New || _seen == Before;

    /// <summary>Whether the backup made for this save may be deleted.</summary>
    internal bool FreesBackup => _seen == LookResult.Old && _isAtRest;

    /// <summary>Compares the file with the versions this save knows.</summary>
    /// <param name="stop">Ends the work.</param>
    /// <returns>The content only with <see cref="LookResult.Old"/>; the receiver disposes it.</returns>
    private async Task<(LookResult Result, SteadyContent? Content)> LookAsync(
        CancellationToken stop
    )
    {
        _seen = null;
        var look = await target
            .LookAsync(basedOn, _moves == 0 ? null : written, stop)
            .ConfigureAwait(false);
        _isAtRest = look.Content is not null && IsAtRest(look.Content);
        _seen = look.Result;
        return look;
    }

    private bool IsAtRest(SteadyContent content)
    {
        try
        {
            return target.IsUnchanged(content);
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            // Then the backup stays.
            return false;
        }
    }

    /// <summary>
    /// Looks once more when the save ended after something was done, so that no file stays without need.
    /// </summary>
    internal async Task SettleAsync()
    {
        if (_seen is null)
        {
            await LookOnceAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Gives the new version the rights of the old one.</summary>
    /// <exception cref="SaveException">It did not get them.</exception>
    internal void CopyRights()
    {
        _seen = null;
        try
        {
            os.CopyAccess(target.Path, File);
            step?.Invoke(SaveStep.RightsCopied);
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            // The temporary file can be the one that is missing.
            throw target.IsGone(target.Path)
                ? new SaveException(NotSame(LookResult.Missing))
                : new SaveException(
                    OsTraits.IsMissing(e) ? SaveError.Failed : SaveError.RightsNotCopied
                );
        }
    }

    /// <summary>
    /// Compares the old version and moves the new one into its place, again and again while another program
    /// holds the file. Each try compares anew: the holder can be writing.
    /// </summary>
    /// <exception cref="SaveException">It ended early.</exception>
    internal async Task<SaveResult> RunAsync()
    {
        Protect();
        try
        {
            return await TryAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_moves > 0)
        {
            // The drive can have made the move since the last look.
            if (
                await JudgeAsync(await LookOnceAsync().ConfigureAwait(false))
                    .ConfigureAwait(false) is
                { } result
            )
            {
                return result;
            }
            throw;
        }
    }

    private async Task<SaveResult> TryAsync()
    {
        var start = clock.GetTimestamp();
        while (true)
        {
            var (look, old) = await LookAsync(cancel).ConfigureAwait(false);
            using (old)
            {
                if (await JudgeAsync(look).ConfigureAwait(false) is { } early)
                {
                    return early;
                }
                if ((old is null || CopyLateRights(old)) && Move() is { } saved)
                {
                    return saved;
                }
            }
            if (
                await JudgeAsync(await LookOnceAsync().ConfigureAwait(false))
                    .ConfigureAwait(false) is
                { } result
            )
            {
                return result;
            }
            if (
                (_failure is not null && !os.CanBeHeld(_failure))
                || clock.GetElapsedTime(start) >= OsTraits.Patience
            )
            {
                return new SaveResult.Failed(_reason);
            }
            await Task.Delay(_pause, cancel).ConfigureAwait(false);
        }
    }

    /// <summary>The result when the file is not in the state the save starts from.</summary>
    /// <param name="look">What was found.</param>
    internal SaveResult NotSame(LookResult look) =>
        look switch
        {
            LookResult.Unreadable => new SaveResult.Failed(SaveError.Held),
            LookResult.Away => new SaveResult.Failed(SaveError.Failed),
            _ when basedOn is null => new SaveResult.Failed(SaveError.Exists),
            _ => new SaveResult.Changed(look == LookResult.Missing),
        };

    /// <summary>Gives the new version the name it keeps when the move goes wrong.</summary>
    private void Protect()
    {
        try
        {
            File = TemporaryFile.Protect(File, os);
            step?.Invoke(SaveStep.Protected);
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            throw new SaveException(os.IsDiskFull(e) ? SaveError.DiskFull : SaveError.Failed);
        }
    }

    /// <summary>
    /// Copies the rights again, which the user can have narrowed during the look, and checks that this took
    /// nothing from the look: the file still has its length and time.
    /// </summary>
    /// <returns>False when another look has to follow.</returns>
    private bool CopyLateRights(SteadyContent old)
    {
        _reason = SaveError.Held;
        try
        {
            CopyRights();
            return target.IsUnchanged(old);
        }
        catch (SaveException e) when (_moves > 0)
        {
            // The next look finds out more, also about a move that was made late.
            _reason = e.Result is SaveResult.Failed failed ? failed.Error : SaveError.Failed;
            return false;
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            // The next look tells what became of the file.
            return false;
        }
    }

    private SaveResult.Saved? Move()
    {
        try
        {
            step?.Invoke(SaveStep.ComparedAgain);
            cancel.ThrowIfCancellationRequested();
            MoveTo(TimeSpan.Zero, isNew: basedOn is null);
            step?.Invoke(SaveStep.Moved);
            return Saved();
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            _failure = e;
            _reason =
                os.CanBeHeld(e) ? SaveError.Held
                : e is UnauthorizedAccessException ? SaveError.FolderReadOnly
                : SaveError.Failed;
            return null;
        }
    }

    private void MoveTo(TimeSpan patience, bool isNew)
    {
        _seen = null;
        _moves++;
        if (isNew)
        {
            os.MoveNewFile(File, target.Path, patience);
        }
        else
        {
            os.ReplaceFile(File, target.Path, patience);
        }
        _seen = LookResult.New;
    }

    /// <summary>Tells what a look means for the save.</summary>
    /// <returns>Null when the save can go on from the state it started with.</returns>
    private async Task<SaveResult?> JudgeAsync(LookResult look)
    {
        if (look == LookResult.New)
        {
            return Saved();
        }
        if (look == Before)
        {
            return null;
        }
        if (_moves == 0)
        {
            return NotSame(look);
        }
        if (
            look == LookResult.Other
            && basedOn is null
            && _moves == 1
            && _failure is not null
            && os.IsTaken(_failure)
        )
        {
            // The move was refused for the name, so it is as if none was tried.
            _moves = 0;
            return new SaveResult.Failed(SaveError.Exists);
        }
        if (look == LookResult.Missing)
        {
            // The replacement stopped half way, so the new version gets the name.
            try
            {
                MoveTo(OsTraits.Patience, isNew: true);
                return Saved();
            }
            catch (Exception e) when (LocalTarget.IsOfDrive(e))
            {
                look = await LookOnceAsync().ConfigureAwait(false);
            }
            if (look == LookResult.New)
            {
                return Saved();
            }
            if (look == LookResult.Old)
            {
                return new SaveResult.Failed(_reason);
            }
        }
        return Kept(look);
    }

    /// <summary>
    /// Names the file with the new version, which stays: the backup can be missing, and the database is
    /// only in memory then.
    /// </summary>
    private SaveResult Kept(LookResult look)
    {
        var isReachable = look is LookResult.Other or LookResult.Missing;
        if (isReachable && target.IsGone(File))
        {
            // It had the name for a moment, and another program took it away.
            return new SaveResult.Changed(look == LookResult.Missing);
        }
        if (isReachable && TemporaryFile.IsThere(File))
        {
            File = TemporaryFile.Show(File, os);
            return new SaveResult.KeptAside(
                LocalStore.ReferenceOf(File),
                LocalStore.StampOf(written, target.FolderId)
            );
        }
        return new SaveResult.Unknown(
            LocalStore.StampOf(written, target.FolderId),
            LocalStore.ReferenceOf(File)
        );
    }

    /// <summary>Looks after something was done. A cancel does not end it, but limits it.</summary>
    private async Task<LookResult> LookOnceAsync()
    {
        try
        {
            var (look, content) = await LookAsync(end).ConfigureAwait(false);
            content?.Dispose();
            return look;
        }
        catch (OperationCanceledException)
        {
            _seen = LookResult.Unreadable;
            return LookResult.Unreadable;
        }
    }

    private SaveResult.Saved Saved() => new(LocalStore.StampOf(written, target.FolderId));
}
