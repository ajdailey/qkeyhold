using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using QKeyhold.Core.IO;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Storage;

/// <summary>
/// One save. The result says which version stands under the name. <see cref="LocalMove"/> says what may be
/// deleted at the end.
/// </summary>
/// <remarks>
/// Between the last look at the old version and the move lies the check of its length and time, so a
/// change is overwritten unseen only when it falls between that check and the move, or when it keeps
/// length and time and falls between the last reading of the changed part and the move.
/// </remarks>
/// <param name="path">The full path the user chose.</param>
/// <param name="longest">The most bytes of a database.</param>
/// <param name="content">Writes the new version and checks what was written.</param>
/// <param name="basedOn">The version to replace, or null for a new file.</param>
/// <param name="folder">
/// What <see cref="OsTraits.FolderId"/> said when that version was read; null for a new file.
/// </param>
/// <param name="backups">Gets the version that is replaced.</param>
/// <param name="os">Moves files and creates them for this account only.</param>
/// <param name="log">Receives what could not be cleaned up.</param>
/// <param name="clock">Tells when to stop trying.</param>
/// <param name="step">Runs after each step; null in the program.</param>
internal sealed class LocalSave(
    string path,
    int longest,
    IStoredContent content,
    FileStamp? basedOn,
    string? folder,
    DatabaseBackups backups,
    OsTraits os,
    ILogger log,
    TimeProvider clock,
    Action<SaveStep>? step
)
{
    /// <summary>
    /// For all looks after a cancel together; the program waits 5 s for its tasks at the end.
    /// </summary>
    private static readonly TimeSpan _afterCancel = TimeSpan.FromSeconds(4);

    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(50);

    private LocalTarget _target = null!;
    private string? _temporary;
    private string? _backup;
    private LocalMove? _move;

    /// <summary>Runs the save.</summary>
    /// <param name="cancel">Ends it until the move.</param>
    internal async Task<SaveResult> RunAsync(CancellationToken cancel)
    {
        using var end = new CancellationTokenSource(Timeout.InfiniteTimeSpan, clock);
        using var _ = cancel.Register(() => end.CancelAfter(_afterCancel));
        // Until the end, or another save could count on a backup that this one deletes. Without a turn
        // there is no backup to delete.
        FileStream? turn = null;
        try
        {
            _target = FindTarget();
            var written = await WriteAsync(cancel).ConfigureAwait(false);
            _move = new LocalMove(
                _target,
                _temporary!,
                basedOn,
                written,
                os,
                clock,
                step,
                cancel,
                end.Token
            );
            SaveResult result;
            if (basedOn is null)
            {
                // The move itself refuses a file that is there.
                result = await _move.RunAsync().ConfigureAwait(false);
            }
            else
            {
                turn = await TurnAsync(cancel).ConfigureAwait(false);
                await BackUpAsync(_move, cancel).ConfigureAwait(false);
                result = await _move.RunAsync().ConfigureAwait(false);
            }
            if (result is SaveResult.Saved or SaveResult.KeptAside or SaveResult.Unknown)
            {
                FlushFolder();
            }
            if (
                result is SaveResult.Saved
                && turn is not null
                && backups.IsNeeded(content.ReplacesOldFormat)
            )
            {
                backups.Prune(_target.RealPath);
                step?.Invoke(SaveStep.Pruned);
            }
            return result;
        }
        catch (SaveException e)
        {
            return e.Result;
        }
        finally
        {
            try
            {
                await CleanUpAsync().ConfigureAwait(false);
            }
            finally
            {
                turn?.Dispose();
            }
        }
    }

    /// <summary>Deletes what nobody needs. What is not proven to be needless stays.</summary>
    private async Task CleanUpAsync()
    {
        if (_move is null)
        {
            Remove(_temporary);
            return;
        }
        if (_backup is not null || !_move.FreesNew)
        {
            await _move.SettleAsync().ConfigureAwait(false);
        }
        if (_move.FreesNew)
        {
            Remove(_move.File);
        }
        if (_move.FreesBackup)
        {
            Remove(_backup);
        }
    }

    /// <summary>Follows the links and refuses a file that may not be replaced.</summary>
    private LocalTarget FindTarget()
    {
        LocalTarget? found = null;
        try
        {
            found = new LocalTarget(path, longest, os, clock);
            return backups.Holds(found.RealPath) ? throw new SaveException(SaveError.IsBackup)
                : basedOn is null || os.CanWrite(found.Path) ? found
                : throw new SaveException(SaveError.ReadOnly);
        }
        catch (NotAFileException) when (found is not null && found.HasFolder())
        {
            throw new SaveException(new SaveResult.Changed(IsMissing: false));
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            // Without its drive nothing is known about it.
            throw OsTraits.IsMissing(e)
            && found is not null
            && LocalTarget.IsThere(found.Folder, folder, os)
                ? new SaveException(new SaveResult.Changed(IsMissing: true))
                : new SaveException(SaveError.Failed);
        }
    }

    /// <summary>Writes the new version beside the old one, reads it back and has it checked.</summary>
    private async Task<FileStamp> WriteAsync(CancellationToken cancel)
    {
        FileStream file;
        try
        {
            TemporaryFile.RemoveAbandoned(_target.Folder, os, clock);
            (_temporary, file) = TemporaryFile.Create(_target.Folder, os);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new SaveException(
                os.IsDiskFull(e) ? SaveError.DiskFull
                : e is UnauthorizedAccessException ? SaveError.FolderReadOnly
                : SaveError.Failed
            );
        }
        await using var _ = file.ConfigureAwait(false);
        try
        {
            step?.Invoke(SaveStep.Created);
            if (content.Write(file, cancel) is { } refusal)
            {
                throw new SaveException(new SaveResult.Failed(SaveError.Refused, refusal));
            }
            step?.Invoke(SaveStep.Written);
            file.Flush(flushToDisk: true);
            step?.Invoke(SaveStep.Flushed);
            file.Seek(0, SeekOrigin.Begin);
            if (await content.CheckAsync(file, cancel).ConfigureAwait(false) is { } error)
            {
                throw new SaveException(error);
            }
            file.Seek(0, SeekOrigin.Begin);
            var hash = await SHA256.HashDataAsync(file, cancel).ConfigureAwait(false);
            var stamp = new FileStamp(
                file.Length,
                File.GetLastWriteTimeUtc(file.SafeFileHandle),
                Convert.ToHexString(hash)
            );
            step?.Invoke(SaveStep.Checked);
            await file.DisposeAsync().ConfigureAwait(false);
            step?.Invoke(SaveStep.Closed);
            return stamp;
        }
        catch (ArgumentOutOfRangeException)
        {
            // What .NET throws when the system limits the size of a file.
            throw new SaveException(SaveError.TooLarge);
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            throw new SaveException(os.IsDiskFull(e) ? SaveError.DiskFull : SaveError.Failed);
        }
    }

    /// <summary>
    /// Waits until no other session of this program, in any process of the account, is between its look at
    /// the old version and its move.
    /// </summary>
    /// <returns>The turn, or null when there is no folder for it and no backup is due.</returns>
    private async Task<FileStream?> TurnAsync(CancellationToken cancel)
    {
        for (var start = clock.GetTimestamp(); ; )
        {
            try
            {
                return backups.Lock(_target.RealPath);
            }
            catch (Exception e) when (LocalTarget.IsOfDrive(e))
            {
                if (!os.CanBeHeld(e))
                {
                    return backups.IsNeeded(content.ReplacesOldFormat)
                        ? throw new SaveException(SaveError.BackupFailed)
                        : null;
                }
                if (clock.GetElapsedTime(start) >= OsTraits.Patience)
                {
                    throw new SaveException(SaveError.Held);
                }
            }
            await Task.Delay(_pause, cancel).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Backs up the old version from the very bytes that were compared, and prepares the rights of the new
    /// one.
    /// </summary>
    private async Task BackUpAsync(LocalMove move, CancellationToken cancel)
    {
        var (look, old) = await _target.LookAsync(basedOn, null, cancel).ConfigureAwait(false);
        using (old)
        {
            if (old is null)
            {
                throw new SaveException(move.NotSame(look));
            }
            try
            {
                step?.Invoke(SaveStep.Compared);
                cancel.ThrowIfCancellationRequested();
                _backup = backups.Add(_target.RealPath, old, content.ReplacesOldFormat, cancel);
                step?.Invoke(SaveStep.BackedUp);
            }
            catch (Exception e) when (LocalTarget.IsOfDrive(e))
            {
                throw new SaveException(SaveError.BackupFailed);
            }
        }
        move.CopyRights();
    }

    private void FlushFolder()
    {
        try
        {
            os.FlushFolder(_target.Folder);
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            // The new version is in place, which is all the result says.
            log.LogWarning("The folder was not flushed: {Reason}", e.GetType().Name);
        }
    }

    private void Remove(string? path)
    {
        if (path is null)
        {
            return;
        }
        try
        {
            os.DeleteFile(path, OsTraits.Patience);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The result of the save stands. A later save deletes the file, unless it has the name that
            // Protect gave it.
            log.LogWarning("A temporary file stays: {Reason}", e.GetType().Name);
        }
    }
}
