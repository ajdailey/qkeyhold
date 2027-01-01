using QKeyhold.Core.IO;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Databases;

/// <summary>What sessions work with.</summary>
/// <param name="Reader">Opens databases.</param>
/// <param name="Writer">Writes them.</param>
/// <param name="Store">Keeps them.</param>
public sealed record DatabaseServices(
    IDatabaseReader Reader,
    IDatabaseWriter Writer,
    IDatabaseStore Store
)
{
    /// <summary>Keeps edits that are not saved, or null for none.</summary>
    public RecoveryFolder? Recovery { get; init; }

    /// <summary>Merges versions, or null when no session does.</summary>
    public IDatabaseMerger? Merger { get; init; }
}

/// <summary>
/// An open database with its place, the key of its file and the version it is based on. It keeps the
/// derived key, never the password.
/// </summary>
/// <remarks>
/// The methods block for seconds: call them from a worker, one at a time. An edit fails while the
/// database is written and compared; a later one is not in the file, and
/// <see cref="HasUnsavedChanges"/> stays true. <see cref="OperationCanceledException"/> means that
/// nothing was saved. <see cref="Dispose"/> and <see cref="LockAsync"/> can come from any thread at any
/// time.
/// </remarks>
public sealed class DatabaseSession : IDisposable
{
    /// <summary>The most bytes of a key file. A larger one is most likely another file by mistake.</summary>
    public const int LongestKeyFile = 64 << 20;

    private readonly DatabaseServices _services;
    private readonly SessionState _state;
    private readonly SessionRecovery _recovery;
    private readonly SessionSaver _saver;
    private readonly SessionWatch _watch;
    private readonly SessionUse _use = new();
    private readonly SessionOffers _offers = new();
    private readonly SessionEnd _end;

    /// <summary>Takes over a database and its key.</summary>
    /// <param name="services">What the session works with.</param>
    /// <param name="reference">The place of the database.</param>
    /// <param name="database">The database.</param>
    /// <param name="key">Its key.</param>
    /// <param name="stamp">The version it is based on, or null for a new one.</param>
    /// <param name="recovered">The recovery file it came from, or null.</param>
    /// <param name="isSaved">Whether the version has the content of the database.</param>
    internal DatabaseSession(
        DatabaseServices services,
        DatabaseReference reference,
        IOpenDatabase database,
        DerivedKey key,
        DatabaseStamp? stamp,
        RecoverySlot? recovered,
        bool isSaved
    )
    {
        (_services, Reference) = (services, reference);
        _state = new SessionState(database, key, stamp, isSaved);
        _recovery = new SessionRecovery(services, reference, _state);
        _saver = new SessionSaver(services, reference, _state, _recovery);
        _watch = new SessionWatch(services.Store, reference, _state, _use.WaitAsync);
        _end = new SessionEnd(services.Recovery, _state, _use, _recovery, _watch, _offers);
        if (recovered is not null)
        {
            _recovery.Adopt(recovered);
        }
    }

    /// <summary>The place of the database.</summary>
    public DatabaseReference Reference { get; }

    /// <summary>The database, until the session is disposed.</summary>
    public IOpenDatabase Database => _state.Database;

    /// <summary>
    /// Whether the database has edits its file does not have, or the session <see cref="IsUnsettled"/>.
    /// </summary>
    public bool HasUnsavedChanges => _state.HasUnsavedChanges;

    /// <summary>True after <see cref="SaveResult.Unknown"/>, until the file shows its version.</summary>
    public bool IsUnsettled => _state.IsUnsettled;

    /// <summary>
    /// Creates a database and saves it where nothing may be yet. The file is opened with the password and
    /// the key file before it gets its name.
    /// </summary>
    /// <param name="services">What the session works with.</param>
    /// <param name="reference">The place of the database.</param>
    /// <param name="settings">Its settings, the cost of its key included.</param>
    /// <param name="password">The password or null; the caller keeps and disposes it.</param>
    /// <param name="keyFile">The key file or null, of at most <see cref="LongestKeyFile"/>.</param>
    /// <param name="cancel">Ends the work until the database takes its place.</param>
    /// <exception cref="ArgumentException">A setting is outside of what the format has.</exception>
    public static async Task<CreateResult> CreateAsync(
        DatabaseServices services,
        DatabaseReference reference,
        NewDatabase settings,
        SecretText? password,
        SteadyFile? keyFile,
        CancellationToken cancel
    )
    {
        using var keyBytes = await SessionKey.ReadFileAsync(keyFile, cancel).ConfigureAwait(false);
        var cost = settings.Header.KeyDerivation;
        var refused = SessionKey.Refuse(cost, null)
            ?? SessionKey.Refuse(services, keyFile, keyBytes);
        if (refused is not null)
        {
            return new CreateResult.NoKey(refused);
        }
#pragma warning disable CA2000 // The caller keeps the password; the session disposes the rest.
        var credentials = SessionKey.Join(password, keyBytes);
        var database = services.Writer.Create(settings);
        DatabaseSession? session = null;
        try
        {
            var result = services.Writer.DeriveKey(credentials, cost, cancel);
            if (result is not DeriveResult.Derived(var key))
            {
                return new CreateResult.NoKey(
                    new KeyChangeResult.Refused(((DeriveResult.Refused)result).Error)
                );
            }
            session = new DatabaseSession(
                services,
                reference,
                database,
                key,
                null,
                null,
                isSaved: false
            );
#pragma warning restore CA2000
            using var content = session._saver.Content(key, credentials, keyFile, false);
            var saved = await session._saver.SaveAsync(content, null, cancel).ConfigureAwait(false);
            if (saved is not SaveResult.Saved)
            {
                return new CreateResult.NotSaved(saved);
            }
            var created = new CreateResult.Created(session);
            session = null;
            database = null;
            return created;
        }
        finally
        {
            session?.Dispose();
            database?.Dispose();
        }
    }

    /// <summary>Opens a database.</summary>
    /// <param name="services">What the session works with.</param>
    /// <param name="reference">The place of the database.</param>
    /// <param name="password">
    /// The password, or null when nothing was typed; the caller keeps and disposes it. With a key file null
    /// means no password, and an empty one if that is refused as a wrong key.
    /// </param>
    /// <param name="keyFile">The key file or null, of at most <see cref="LongestKeyFile"/>.</param>
    /// <param name="limits">The most the key derivation may cost.</param>
    /// <param name="cancel">Ends the work.</param>
    public static async Task<SessionResult> OpenAsync(
        DatabaseServices services,
        DatabaseReference reference,
        SecretText? password,
        SteadyFile? keyFile,
        KeyDerivationLimits limits,
        CancellationToken cancel
    )
    {
        var loaded = await services.Store.OpenAsync(reference, cancel).ConfigureAwait(false);
        if (loaded is not LoadResult.Loaded(var content, var stamp))
        {
            return new SessionResult.NotLoaded(((LoadResult.Failed)loaded).Error);
        }
        using (content)
        {
            using var keyBytes = await SessionKey
                .ReadFileAsync(keyFile, cancel)
                .ConfigureAwait(false);
            if (keyFile is not null && keyBytes is null)
            {
                return new SessionResult.NoKeyFile();
            }
#pragma warning disable CA2000 // The session disposes the database and the key.
            var result = SessionKey.Open(
                services.Reader,
                content,
                password,
                keyBytes,
                limits,
                cancel
            );
            if (result is not OpenResult.Opened(var database, var key))
            {
                return new SessionResult.NotOpened(result);
            }
            // The user can open a recovery file itself. Its note must not stay in what is saved, and its
            // header is that of the file.
            var header = database.Header;
            database.TakeNote()?.Dispose();
            database.MarkSaved(header);
            return new SessionResult.Opened(
                new(services, reference, database, key, stamp, null, isSaved: true)
            );
#pragma warning restore CA2000
        }
    }

    /// <summary>
    /// Saves the database. A version another program wrote since is never replaced; the result is
    /// <see cref="SaveResult.Changed"/> then.
    /// </summary>
    /// <param name="convertsOldVersion">
    /// True when the user has agreed that KDBX 3.1 becomes KDBX 4. The backup of the old file is kept.
    /// </param>
    /// <param name="cancel">Ends the work until the new version takes its place.</param>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public async Task<SaveResult> SaveAsync(bool convertsOldVersion, CancellationToken cancel)
    {
        using var use = _use.Take();
        if (await _saver.SettleAsync(true, cancel).ConfigureAwait(false) is { } open)
        {
            return open;
        }
        using var content = _saver.Content(convertsOldVersion);
        return await _saver.SaveAsync(content, null, cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes the database to a new place, where nothing may be yet. The session stays with its own file
    /// and version, and what it has not saved there counts as unsaved. While a changed key
    /// <see cref="IsUnsettled"/>, the copy has the key from before the change.
    /// </summary>
    /// <param name="target">The new place.</param>
    /// <param name="convertsOldVersion">As for <see cref="SaveAsync(bool, CancellationToken)"/>.</param>
    /// <param name="cancel">Ends the work until the copy takes its place.</param>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public async Task<SaveResult> SaveCopyAsync(
        DatabaseReference target,
        bool convertsOldVersion,
        CancellationToken cancel
    )
    {
        using var use = _use.Take();
        await _saver.SettleAsync(true, cancel).ConfigureAwait(false);
        using var content = _saver.Content(convertsOldVersion);
        return await _saver.CopyAsync(target, content, cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// Finds out how the operation ended that returned <see cref="SaveResult.Unknown"/> first, and so which
    /// password is valid: that of a change answered with <see cref="KeyChangeResult.Unsettled"/> never is.
    /// </summary>
    /// <param name="cancel">Ends the work.</param>
    /// <returns>
    /// <see cref="SaveResult.Saved"/> when the new version is in place, <see cref="SaveError.Failed"/> when
    /// the old one is, <see cref="SaveResult.Changed"/> when neither is, <see cref="SaveResult.Unknown"/>
    /// while the file cannot be read, and null when nothing was open.
    /// </returns>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public async Task<SaveResult?> SettleAsync(CancellationToken cancel)
    {
        using var use = _use.Take();
        return await _saver.SettleAsync(false, cancel).ConfigureAwait(false);
    }

    /// <summary>Saves the database with a new password, key file or both.</summary>
    /// <param name="password">The new password or null; the caller keeps and disposes it.</param>
    /// <param name="keyFile">The key file or null. It is read again once the database is written.</param>
    /// <param name="cost">The key derivation, or null for the one the database has.</param>
    /// <param name="convertsOldVersion">As for <see cref="SaveAsync(bool, CancellationToken)"/>.</param>
    /// <param name="cancel">Ends the work until the new version takes its place.</param>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public Task<KeyChangeResult> ChangeKeyAsync(
        SecretText? password,
        SteadyFile? keyFile,
        KeyDerivationCost? cost,
        bool convertsOldVersion,
        CancellationToken cancel
    ) => ChangeAsync(password, keyFile, cost, isNewKey: true, convertsOldVersion, cancel);

    /// <summary>
    /// Saves the database with another cost of the key derivation. That needs the present password and key
    /// file, which are checked: a mistyped password would become the new one otherwise.
    /// </summary>
    /// <param name="password">The present password or null; the caller keeps and disposes it.</param>
    /// <param name="keyFile">The present key file or null.</param>
    /// <param name="cost">The new key derivation.</param>
    /// <param name="convertsOldVersion">As for <see cref="SaveAsync(bool, CancellationToken)"/>.</param>
    /// <param name="cancel">Ends the work until the new version takes its place.</param>
    /// <returns>
    /// <see cref="DatabaseError.WrongKey"/> when password or key file are not the present ones.
    /// </returns>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public Task<KeyChangeResult> ChangeCostAsync(
        SecretText? password,
        SteadyFile? keyFile,
        KeyDerivationCost cost,
        bool convertsOldVersion,
        CancellationToken cancel
    ) => ChangeAsync(password, keyFile, cost, isNewKey: false, convertsOldVersion, cancel);

    /// <summary>
    /// Clears the key and the database first and at once, then gives up the files. An operation that is
    /// running ends with a failure, or with a whole file when the new version was already checked. A key
    /// derivation ends early too.
    /// </summary>
    /// <remarks>
    /// Edits that are not saved stay in the recovery file as it was written last. <see cref="LockAsync"/>
    /// writes it once more, and <see cref="DiscardAsync"/> removes it. While a lock runs nothing happens: it
    /// clears the key itself, within its limit.
    /// </remarks>
    public void Dispose() => _end.Dispose();

    /// <summary>Whether edits exist that no recovery file, no copy and not the database has.</summary>
    public bool NeedsRecovery => _recovery.IsDue;

    /// <summary>
    /// Writes the recovery file if edits exist that it does not have. It can overlap with every other
    /// operation. An edit waits for as long as the database is copied in memory.
    /// </summary>
    /// <param name="cancel">Ends the work. The earlier file stays then.</param>
    public RecoveryResult WriteRecovery(CancellationToken cancel) => _recovery.Write(cancel);

    /// <summary>Writes the recovery file at each interval until the session ends.</summary>
    /// <param name="report">Gets each result but <see cref="RecoveryResult.NotNeeded"/>.</param>
    /// <param name="cancel">Ends the work.</param>
    public async Task RunRecoveryAsync(Action<RecoveryResult> report, CancellationToken cancel)
    {
        if (_services.Recovery is not { } folder)
        {
            return;
        }
        using var ends = CancellationTokenSource.CreateLinkedTokenSource(cancel, _state.Ending);
        try
        {
            while (true)
            {
                await Task.Delay(folder.Settings.Interval, folder.Clock, ends.Token)
                    .ConfigureAwait(false);
                // During an edit it tries again soon, not at the next interval.
                var result = await _recovery.WriteSurelyAsync(ends.Token).ConfigureAwait(false);
                // Not the token of both, which learns of the end later when the pool is busy.
                cancel.ThrowIfCancellationRequested();
                _state.Ending.ThrowIfCancellationRequested();
                if (result != RecoveryResult.NotNeeded)
                {
                    report(result);
                }
            }
        }
        catch (OperationCanceledException) when (_state.Ending.IsCancellationRequested)
        {
            // The end of the session is the usual end.
        }
    }

    /// <summary>
    /// Ends the session and keeps its edits: writes the recovery file, lets a running save end, and clears
    /// the key and the database. The key is cleared within <see cref="RecoverySettings.LockLimit"/> in every
    /// case, also when the drive does not answer and the call takes longer; a write that hangs then has the
    /// keys of its one file only. A change of the key that runs has its new key cleared too, and the edits get
    /// a file with each of the two. No edit and no other operation starts from here on. At the limit the result
    /// can be <see cref="LockResult.Lost"/> although a save that runs still stores the edits.
    /// </summary>
    /// <remarks>
    /// It blocks while the file is written: call it from a worker. Await it before the next unlock of the same
    /// database, whose look would find the file in use otherwise.
    /// </remarks>
    /// <returns>What the drive has at the end. A second call returns the result of the first.</returns>
    /// <exception cref="ObjectDisposedException">The session was disposed or discarded.</exception>
    public Task<LockResult> LockAsync() => _end.LockAsync();

    /// <summary>
    /// Ends the session after the user gave up the edits: clears the key and the database, then removes the
    /// recovery file.
    /// </summary>
    /// <remarks>
    /// It blocks while the file is removed: call it from a worker. A save whose new version was already
    /// checked goes on and can still put the edits into the database.
    /// </remarks>
    /// <returns>
    /// False when a recovery file stays or can still be there: a program holds it, or the drive is away or
    /// does not answer. The next unlock finds it.
    /// </returns>
    /// <exception cref="ObjectDisposedException">The session ended before.</exception>
    public Task<bool> DiscardAsync() => _end.DiscardAsync();

    /// <summary>
    /// Tells whether another program changed the database since the version the session is based on. Ask
    /// when the window becomes active and before the user starts an edit: a watch can miss a change.
    /// </summary>
    /// <param name="cancel">Ends the work.</param>
    /// <returns><see cref="VersionResult.Found"/> when it did not.</returns>
    /// <exception cref="ObjectDisposedException">The session ended.</exception>
    public Task<VersionResult> LookAsync(CancellationToken cancel) => _watch.LookAsync(cancel);

    /// <summary>
    /// Waits until another program has changed or removed the database, or its drive went away or came back.
    /// One call at a time; call it again after each result but null.
    /// </summary>
    /// <param name="cancel">Ends the wait. What it was about to tell is told by the next call.</param>
    /// <returns>
    /// <see cref="VersionResult.Other"/> after a change, <see cref="VersionResult.Unreadable"/> once when the
    /// database cannot be read any more, and <see cref="VersionResult.Found"/> when it can be again and did
    /// not change. Null when the system cannot watch it or the session ends.
    /// </returns>
    public Task<VersionResult?> WaitForChangeAsync(CancellationToken cancel) =>
        _watch.WaitAsync(cancel);

    /// <summary>
    /// Reads the version that another program saved, and plans its merge into the open database. Nothing
    /// changes, and edits can go on. Ask the user before <see cref="ApplyMergeAsync"/>.
    /// </summary>
    /// <param name="password">
    /// The password of the other version, or null; the caller keeps and disposes it. Without password and key
    /// file the key of the session is tried, and <see cref="MergeResult.NeedsKey"/> asks for them.
    /// </param>
    /// <param name="keyFile">Its key file, or null.</param>
    /// <param name="limits">The most the key derivation may cost.</param>
    /// <param name="cancel">Ends the work.</param>
    /// <exception cref="InvalidOperationException">The services have no merger, or another operation runs.</exception>
    /// <exception cref="ObjectDisposedException">The session ended.</exception>
    public async Task<MergeResult> PlanMergeAsync(
        SecretText? password,
        SteadyFile? keyFile,
        KeyDerivationLimits limits,
        CancellationToken cancel
    )
    {
        using var use = _use.Take();
        return await new SessionMerger(_services, Reference, _state, _saver)
            .PlanAsync(password, keyFile, limits, cancel)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Merges as planned, as one unsaved edit, and disposes the plan. From then on the session is based on
    /// the version it merged: the next save replaces that one without a question, and still asks about a
    /// later one. Call <see cref="SaveAsync(bool, CancellationToken)"/> right after when the user wanted to
    /// save.
    /// </summary>
    /// <param name="merge">A plan of this session.</param>
    /// <param name="key">
    /// The version whose password and key file the database has from here on; cipher, compression and key
    /// derivation go with them. Ask the user when <see cref="SessionMerge.HasOtherKey"/>, else give
    /// <see cref="MergeSide.Open"/>. Until the next save the file has its own, and a lock keeps the edits for
    /// both.
    /// </param>
    /// <param name="cancel">Ends the work. The database is as before then.</param>
    /// <returns>
    /// Anything but <see cref="MergeOutcome.Applied"/> changed nothing, and the caller disposes the plan.
    /// </returns>
    /// <exception cref="InvalidOperationException">An edit or another operation runs.</exception>
    /// <exception cref="ObjectDisposedException">The session ended, or the plan was disposed.</exception>
    public async Task<MergeOutcome> ApplyMergeAsync(
        SessionMerge merge,
        MergeSide key,
        CancellationToken cancel
    )
    {
        using var use = _use.Take();
        return await new SessionMerger(_services, Reference, _state, _saver)
            .ApplyAsync(merge, key, cancel)
            .ConfigureAwait(false);
    }

    internal DatabaseServices Services => _services;

    internal SessionState State => _state;

    internal SessionOffers Offers => _offers;

    internal IDisposable Use() => _use.Take();

    private async Task<KeyChangeResult> ChangeAsync(
        SecretText? password,
        SteadyFile? keyFile,
        KeyDerivationCost? cost,
        bool isNewKey,
        bool convertsOldVersion,
        CancellationToken cancel
    )
    {
        using var use = _use.Take();
        return await new SessionKeyChange(_services, _state, _saver, _recovery)
            .RunAsync(password, keyFile, cost, isNewKey, convertsOldVersion, cancel)
            .ConfigureAwait(false);
    }
}
