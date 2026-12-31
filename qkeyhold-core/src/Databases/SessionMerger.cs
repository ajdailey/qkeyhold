using System.Security.Cryptography;
using QKeyhold.Core.IO;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Databases;

/// <summary>Merges the version in the file into the database of a session.</summary>
/// <param name="services">What the session works with.</param>
/// <param name="reference">The place of the database.</param>
/// <param name="state">The database and its key.</param>
/// <param name="saver">Finds out about a save in doubt first.</param>
internal sealed class SessionMerger(
    DatabaseServices services,
    DatabaseReference reference,
    SessionState state,
    SessionSaver saver
)
{
    /// <summary>What to wait before another try while an edit runs.</summary>
    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(10);

    /// <summary>As <see cref="DatabaseSession.PlanMergeAsync"/>.</summary>
    internal async Task<MergeResult> PlanAsync(
        SecretText? password,
        SteadyFile? keyFile,
        KeyDerivationLimits limits,
        CancellationToken cancel
    )
    {
        if (services.Merger is not { } merger)
        {
            throw new InvalidOperationException("The services have no merger.");
        }
        return await state
            .UntilEndAsync(
                ends => ReadAsync(merger, password, keyFile, limits, ends),
                result => (result as MergeResult.Planned)?.Merge.Dispose(),
                cancel
            )
            .ConfigureAwait(false);
    }

    /// <summary>As <see cref="DatabaseSession.ApplyMergeAsync"/>.</summary>
    internal async Task<MergeOutcome> ApplyAsync(
        SessionMerge merge,
        MergeSide key,
        CancellationToken cancel
    )
    {
        if (merge.State != state)
        {
            throw new ArgumentException("A plan of another session.", nameof(merge));
        }
        try
        {
            return await state
                .UntilEndAsync(ends => ApplyToAsync(merge, key, ends), _ => { }, cancel)
                .ConfigureAwait(false);
        }
        catch (InvalidOperationException) when (state.Ending.IsCancellationRequested)
        {
            // The end lets no edit start.
            throw new ObjectDisposedException(nameof(DatabaseSession));
        }
    }

    private async Task<MergeOutcome> ApplyToAsync(
        SessionMerge merge,
        MergeSide key,
        CancellationToken cancel
    )
    {
        var look = await services
            .Store.LookAsync(reference, [merge.Stamp], cancel)
            .ConfigureAwait(false);
        if (look is not VersionResult.Found)
        {
            return look is VersionResult.Other ? MergeOutcome.Outdated : MergeOutcome.Unreadable;
        }
        merge.TakeKey();
        var isApplied = false;
        try
        {
            var outcome = merge.Plan.Apply(
                key,
                merge.HasOtherKey,
                () =>
                {
                    isApplied = true;
                    state.Rebase(merge.Stamp, merge.FileKey, key);
                },
                cancel
            );
            if (outcome == MergeOutcome.Applied)
            {
                merge.Dispose();
            }
            return outcome;
        }
        finally
        {
            if (!isApplied)
            {
                merge.GiveKeyBack();
            }
        }
    }

    private async Task<MergeResult> ReadAsync(
        IDatabaseMerger merger,
        SecretText? password,
        SteadyFile? keyFile,
        KeyDerivationLimits limits,
        CancellationToken cancel
    )
    {
        // Its result says nothing that the file does not say below. One that stays open is no obstacle: the
        // merge ends it.
        await saver.SettleAsync(true, cancel).ConfigureAwait(false);
        var loaded = await services.Store.OpenAsync(reference, cancel).ConfigureAwait(false);
        if (loaded is not LoadResult.Loaded(var content, var stamp))
        {
            return new MergeResult.NotLoaded(((LoadResult.Failed)loaded).Error);
        }
        using (content)
        {
            if (
                state.Stamp?.HasSameContent(stamp) == true
                || state.Unsettled?.Stamp.HasSameContent(stamp) == true
            )
            {
                return new MergeResult.Unchanged();
            }
            using var keyBytes = await SessionKey
                .ReadFileAsync(keyFile, cancel)
                .ConfigureAwait(false);
            if (keyFile is not null && keyBytes is null)
            {
                return new MergeResult.NoKeyFile();
            }
            using var held = state.Hold(keyBytes is null ? [] : [keyBytes]);
#pragma warning disable CA2000 // The caller keeps the password.
            var credentials = SessionKey.Join(password, keyBytes);
#pragma warning restore CA2000
            var hasNone = password is null && keyFile is null;
            var (result, isOther, dropped) = hasNone
                ? Look(OpenAsBefore(content, cancel), null, cancel)
                : Look((OpenWith(content, credentials, limits, cancel), null), credentials, cancel);
            return result switch
            {
                OpenResult.Opened(var database, var key) => await PlanWithAsync(
                        merger,
                        database,
                        key,
                        isOther,
                        dropped,
                        stamp,
                        cancel
                    )
                    .ConfigureAwait(false),
                OpenResult.Refused(
                    (DatabaseError.WrongKey or DatabaseError.WrongKeyOrDamaged)
                        and var error
                ) when hasNone => new MergeResult.NeedsKey(error),
                _ => new MergeResult.NotOpened(result),
            };
        }
    }

    /// <summary>
    /// Opens the file with the key of the session, or with that of the version a merge took over.
    /// </summary>
    /// <returns>The result, and whether password or key file are others than those of the session.</returns>
    private (OpenResult Result, bool? IsOther) OpenAsBefore(
        SteadyContent content,
        CancellationToken cancel
    )
    {
        using (var file = content.OpenRead())
        {
            var result = services.Reader.Open(file, state.Key, cancel);
            if (result is OpenResult.Opened || state.FileKey is null)
            {
                return (result, false);
            }
        }
        using var again = content.OpenRead();
        var earlier = state.FileKey!;
        return (services.Reader.Open(again, earlier.Key, cancel), earlier.IsOther);
    }

    /// <summary>The same with what the user typed.</summary>
    private OpenResult OpenWith(
        SteadyContent content,
        DatabaseCredentials credentials,
        KeyDerivationLimits limits,
        CancellationToken cancel
    )
    {
        using var file = content.OpenRead();
        return services.Reader.Open(file, credentials, limits, cancel);
    }

    /// <summary>
    /// Compares the key of a file that was opened with those of the session. Whether what the user typed opens
    /// the session too, a second key derivation tells: the session keeps no password to compare. When that
    /// fails, nobody knows, and the file counts as not opened.
    /// </summary>
    /// <param name="opened">
    /// The file, and whether its password or key file are others than those of the session, or null when that is
    /// not known.
    /// </param>
    /// <param name="credentials">What the user typed, or null.</param>
    /// <param name="cancel">Ends the work.</param>
    /// <returns>The same, and what a merge would end of a change in doubt.</returns>
    private (OpenResult Result, bool IsOther, DroppedKeyChange Dropped) Look(
        (OpenResult Result, bool? IsOther) opened,
        DatabaseCredentials? credentials,
        CancellationToken cancel
    )
    {
        if (opened.Result is not OpenResult.Opened(var database, var key))
        {
            return (opened.Result, false, DroppedKeyChange.None);
        }
        var isDone = false;
        try
        {
            // The end of the session clears both, also in the middle of a derivation.
            using var held = state.Hold(key, database);
            DatabaseError? failure = null;
            var isOther = opened.IsOther ?? !IsFor(state.Key);
            var dropped = Dropped(database.Header, IsFor);
            if (failure is { } error)
            {
                return (new OpenResult.Refused(error), false, DroppedKeyChange.None);
            }
            isDone = true;
            return (opened.Result, isOther, dropped);

            bool IsFor(DerivedKey own)
            {
                if (IsSame(key, own))
                {
                    return true;
                }
                if (credentials is null)
                {
                    return false;
                }
                var refusal = services.Reader.Check(credentials, own, cancel);
                if (
                    refusal
                    is not (null or DatabaseError.WrongKey or DatabaseError.WrongKeyOrDamaged)
                )
                {
                    failure = refusal;
                }
                return refusal is null;
            }
        }
        finally
        {
            if (!isDone)
            {
                key.Dispose();
                database.Dispose();
            }
        }
    }

    /// <summary>What a merge ends of a change of the key whose save is in doubt.</summary>
    /// <param name="header">That of the file.</param>
    /// <param name="isFor">Whether the file has the password and key file of a key.</param>
    private DroppedKeyChange Dropped(DatabaseHeader header, Func<DerivedKey, bool> isFor)
    {
        if (state.Unsettled is not { } open || open.Key == state.Key)
        {
            return DroppedKeyChange.None;
        }
        // Only a new password or key file has a new time.
        if (open.KeyChanged == state.Database.KeyChanged)
        {
            return header.KeyDerivation == open.Header.KeyDerivation
                ? DroppedKeyChange.None
                : DroppedKeyChange.Cost;
        }
        return isFor(open.Key) ? DroppedKeyChange.None : DroppedKeyChange.Credentials;
    }

    /// <summary>Plans with the other version, which it clears unless the plan has it.</summary>
    private async Task<MergeResult> PlanWithAsync(
        IDatabaseMerger merger,
        IOpenDatabase other,
        DerivedKey key,
        bool isOther,
        DroppedKeyChange dropped,
        DatabaseStamp stamp,
        CancellationToken cancel
    )
    {
        MergeResult? result = null;
        try
        {
            // The end of the session clears both at once, also in the middle of the plan.
            using var held = state.Hold(key, other);
            var fileKey = IsSame(key, state.Key)
                ? null
                : new SessionFileKey(key, other.KeyChanged, isOther);
            // The file can be a recovery file that the user put here.
            other.TakeNote()?.Dispose();
            while (true)
            {
                switch (merger.Plan(state.Database, other, cancel))
                {
                    case MergePlanResult.Planned(var plan):
#pragma warning disable CA2000 // The receiver of the result disposes it.
                        result = new MergeResult.Planned(
                            new SessionMerge(state, plan, other, stamp, fileKey, dropped)
                        );
#pragma warning restore CA2000
                        if (fileKey is null)
                        {
                            key.Dispose();
                        }
                        return result;
                    case MergePlanResult.Refused(MergeRefusal.InUse):
                        await Task.Delay(
                                _pause,
                                services.Recovery?.Clock ?? TimeProvider.System,
                                cancel
                            )
                            .ConfigureAwait(false);
                        break;
                    case MergePlanResult.Refused(var reason):
                        return new MergeResult.Refused(reason);
                }
            }
        }
        finally
        {
            if (result is null)
            {
                key.Dispose();
                other.Dispose();
            }
        }
    }

    private static bool IsSame(DerivedKey one, DerivedKey other)
    {
        // Copies, as another thread can dispose both.
        using var first = one.Key.Copy();
        using var second = other.Key.Copy();
        return CryptographicOperations.FixedTimeEquals(first.Span, second.Span);
    }
}
