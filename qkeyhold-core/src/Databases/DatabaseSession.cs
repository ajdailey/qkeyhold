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
);

/// <summary>
/// An open database with its place, the key of its file and the version it is based on. It keeps the
/// derived key, never the password.
/// </summary>
/// <remarks>
/// The methods block for seconds: call them from a worker, one at a time. An edit fails while the
/// database is written and compared; a later one is not in the file, and
/// <see cref="HasUnsavedChanges"/> stays true. <see cref="OperationCanceledException"/> means that
/// nothing was saved. <see cref="Dispose"/> can come from any thread at any time and does not wait.
/// </remarks>
public sealed class DatabaseSession : IDisposable
{
    /// <summary>The most bytes of a key file. A larger one is most likely another file by mistake.</summary>
    public const int LongestKeyFile = 64 << 20;

    private readonly DatabaseServices _services;
    private readonly SessionState _state;

    /// <summary>1 while an operation runs.</summary>
    private int _uses;

    private DatabaseSession(
        DatabaseServices services,
        DatabaseReference reference,
        IOpenDatabase database,
        DerivedKey key,
        DatabaseStamp? stamp
    )
    {
        (_services, Reference) = (services, reference);
        _state = new SessionState(database, key, stamp);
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
            session = new DatabaseSession(services, reference, database, key, null);
#pragma warning restore CA2000
            using var content = new SessionContent(
                services,
                database,
                key,
                credentials,
                keyFile,
                false,
                session._state.Closed
            );
            var saved = await session.SaveAsync(content, null, cancel).ConfigureAwait(false);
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
    /// <param name="password">The password or null; the caller keeps and disposes it.</param>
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
            using var file = content.OpenRead();
#pragma warning disable CA2000 // The caller keeps the password; the session disposes the rest.
            var result = services.Reader.Open(
                file,
                SessionKey.Join(password, keyBytes),
                limits,
                cancel
            );
            return result is OpenResult.Opened(var database, var key)
                ? new SessionResult.Opened(new(services, reference, database, key, stamp))
                : new SessionResult.NotOpened(result);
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
        using var use = Use();
        if (await SettleAsync(true, cancel).ConfigureAwait(false) is { } open)
        {
            return open;
        }
        using var content = new SessionContent(
            _services,
            Database,
            _state.Key,
            null,
            null,
            convertsOldVersion,
            _state.Closed
        );
        return await SaveAsync(content, null, cancel).ConfigureAwait(false);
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
        using var use = Use();
        await SettleAsync(true, cancel).ConfigureAwait(false);
        using var content = new SessionContent(
            _services,
            Database,
            _state.Key,
            null,
            null,
            convertsOldVersion,
            _state.Closed
        );
        return await StoreAsync(target, content, null, cancel).ConfigureAwait(false);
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
        using var use = Use();
        return await SettleAsync(false, cancel).ConfigureAwait(false);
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
    /// Clears the key and the database, on any thread and without waiting. An operation that is running
    /// ends with a failure, or with a whole file when the new version was already checked. A key
    /// derivation ends early too.
    /// </summary>
    public void Dispose() => _state.Dispose();

    private async Task<KeyChangeResult> ChangeAsync(
        SecretText? password,
        SteadyFile? keyFile,
        KeyDerivationCost? cost,
        bool isNewKey,
        bool convertsOldVersion,
        CancellationToken cancel
    )
    {
        using var use = Use();
        using var ends = CancellationTokenSource.CreateLinkedTokenSource(cancel, _state.Closed);
        try
        {
            if (await SettleAsync(true, cancel).ConfigureAwait(false) is { } open)
            {
                return new KeyChangeResult.Unsettled(open);
            }
            using var keyBytes = await SessionKey
                .ReadFileAsync(keyFile, ends.Token)
                .ConfigureAwait(false);
            var refused = SessionKey.Refuse(cost, _state.Key.Cost)
                ?? SessionKey.Refuse(_services, keyFile, keyBytes);
            if (refused is not null)
            {
                return refused;
            }
#pragma warning disable CA2000 // The caller keeps the password, and the key file is disposed above.
            var credentials = SessionKey.Join(password, keyBytes);
#pragma warning restore CA2000
            if (
                !isNewKey
                && _services.Reader.Check(credentials, _state.Key, ends.Token) is { } wrong
            )
            {
                return new KeyChangeResult.Refused(wrong);
            }
            var result = _services.Writer.DeriveKey(
                credentials,
                cost ?? _state.Key.Cost,
                ends.Token
            );
            return result is DeriveResult.Derived(var key)
                ? new KeyChangeResult.Done(
                    await SaveWithAsync(
                            key,
                            credentials,
                            keyFile,
                            isNewKey,
                            convertsOldVersion,
                            cancel
                        )
                        .ConfigureAwait(false)
                )
                : new KeyChangeResult.Refused(((DeriveResult.Refused)result).Error);
        }
        catch (Exception e) when (IsEnd(e, cancel))
        {
            return new KeyChangeResult.Done(Closed);
        }
    }

    /// <summary>
    /// Saves with another key, which the session takes over with the version, or clears. After
    /// <see cref="SaveResult.Unknown"/> it keeps both keys.
    /// </summary>
    private async Task<SaveResult> SaveWithAsync(
        DerivedKey key,
        DatabaseCredentials credentials,
        SteadyFile? keyFile,
        bool isNewKey,
        bool convertsOldVersion,
        CancellationToken cancel
    )
    {
        var before = Database.KeyChanged;
        SaveResult? saved = null;
        try
        {
            if (isNewKey)
            {
                Database.KeyChanged = DateTime.UtcNow;
            }
            using var content = new SessionContent(
                _services,
                Database,
                key,
                credentials,
                keyFile,
                convertsOldVersion,
                _state.Closed
            );
            saved = await SaveAsync(content, before, cancel).ConfigureAwait(false);
            return saved;
        }
        finally
        {
            if (saved is not (SaveResult.Saved or SaveResult.Unknown))
            {
                Database.KeyChanged = before;
                key.Dispose();
            }
        }
    }

    /// <param name="content">What to save.</param>
    /// <param name="keyChanged">The time of the last change of the key before this save.</param>
    /// <param name="cancel">Ends the work until the move.</param>
    private async Task<SaveResult> SaveAsync(
        SessionContent content,
        DateTime? keyChanged,
        CancellationToken cancel
    )
    {
        var result = await StoreAsync(Reference, content, _state.Stamp, cancel)
            .ConfigureAwait(false);
        switch (result)
        {
            case SaveResult.Saved(var stamp):
                _state.Accept(content.Version(stamp, keyChanged));
                break;
            case SaveResult.Unknown(var stamp, var kept):
                _state.Leave(content.Version(stamp, keyChanged) with { Kept = kept });
                break;
        }
        return result;
    }

    /// <summary>Looks which version the file has after a save that left it open.</summary>
    /// <param name="goesOn">
    /// Whether an operation follows, which needs no result once the state is known.
    /// </param>
    /// <param name="cancel">Ends the work.</param>
    /// <returns>Null when nothing is open.</returns>
    private async Task<SaveResult?> SettleAsync(bool goesOn, CancellationToken cancel)
    {
        if (_state.Unsettled is not { } open)
        {
            return null;
        }
        // Only a file with a version before it leaves a save open that a session goes on from.
        var look = await _services
            .Store.LookAsync(Reference, [open.Stamp, _state.Stamp!], cancel)
            .ConfigureAwait(false);
        switch (look)
        {
            case VersionResult.Found(0):
                _state.Accept(open);
                return goesOn ? null : new SaveResult.Saved(open.Stamp);
            case VersionResult.Found:
                _state.Drop(open);
                return goesOn ? null : new SaveResult.Failed(SaveError.Failed);
            case VersionResult.Other(var isMissing):
                return new SaveResult.Changed(isMissing);
            default:
                return new SaveResult.Unknown(open.Stamp, open.Kept);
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
            return await _services
                .Store.SaveAsync(target, content, basedOn, cancel)
                .ConfigureAwait(false);
        }
        catch (Exception e) when (IsEnd(e, cancel))
        {
            // Who ended the session knows.
            return Closed;
        }
    }

    private static SaveResult.Failed Closed { get; } = new(SaveError.Refused, WriteError.Closed);

    /// <summary>Whether an operation ended because the session did, and not by the caller.</summary>
    private bool IsEnd(Exception e, CancellationToken cancel) =>
        _state.IsClosed
        && (
            e is ObjectDisposedException
            || (e is OperationCanceledException && !cancel.IsCancellationRequested)
        );

    /// <summary>
    /// Takes the session for one operation. Two saves at once would both start from the same version.
    /// </summary>
    private Usage Use()
    {
        ObjectDisposedException.ThrowIf(_state.IsClosed, this);
        return Interlocked.Exchange(ref _uses, 1) == 0
            ? new Usage(this)
            : throw new InvalidOperationException("Another operation uses the session.");
    }

    private readonly struct Usage(DatabaseSession session) : IDisposable
    {
        public void Dispose() => Volatile.Write(ref session._uses, 0);
    }
}
