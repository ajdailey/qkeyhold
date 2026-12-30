using QKeyhold.Core.IO;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Databases;

/// <summary>
/// Finds, opens and deletes the versions of a database that never took its place. A file that the key does
/// not open is left alone and not reported for this database.
/// </summary>
/// <remarks>The methods block for as long as a database takes to open: call them from a worker.</remarks>
public static class UnsavedVersions
{
    /// <summary>
    /// Finds those of an open database, best right after the unlock. One with the content of the database is
    /// deleted without a question.
    /// </summary>
    /// <param name="session">The session. Edits can go on.</param>
    /// <param name="cancel">Ends the work.</param>
    /// <returns>The caller disposes it. The end of the session does so with the recovery files too.</returns>
    /// <exception cref="ObjectDisposedException">The session ended.</exception>
    public static async Task<FoundVersions> FindAsync(
        DatabaseSession session,
        CancellationToken cancel
    )
    {
        using var use = session.Use();
        var result = await session
            .State.UntilEndAsync(
                async ends =>
                {
                    using var present = Present(session.State);
                    return await new UnsavedSearch(session, present)
                        .RunAsync(ends)
                        .ConfigureAwait(false);
                },
                found => found.Dispose(),
                cancel
            )
            .ConfigureAwait(false);
        if (!session.Offers.TryAdd(result.Versions))
        {
            result.Dispose();
            throw new ObjectDisposedException(nameof(DatabaseSession));
        }
        return result;
    }

    /// <summary>
    /// Opens a version as a session of its own, whose edits are not saved. Its save asks as any other when
    /// the database is not the version the edits were made in, and always for a file beside the database.
    /// </summary>
    /// <param name="session">The session that found it; the caller disposes it afterwards.</param>
    /// <param name="version">The version, which the new session takes over.</param>
    /// <param name="cancel">Ends the work.</param>
    /// <exception cref="ObjectDisposedException">The session ended.</exception>
    public static async Task<SessionResult> OpenAsync(
        DatabaseSession session,
        UnsavedVersion version,
        CancellationToken cancel
    )
    {
        using var use = session.Use();
        return await session
            .State.UntilEndAsync(ends => StartAsync(session, version, ends), Undo, cancel)
            .ConfigureAwait(false);
    }

    /// <summary>Deletes a version the user does not want.</summary>
    /// <param name="session">The session that found it.</param>
    /// <param name="version">The version; it is disposed.</param>
    /// <param name="cancel">Ends the work.</param>
    /// <returns>
    /// False when it stays or can still be there: another program changed or holds it, or its drive is away.
    /// </returns>
    /// <exception cref="ObjectDisposedException">The session ended.</exception>
    public static async Task<bool> DeleteAsync(
        DatabaseSession session,
        UnsavedVersion version,
        CancellationToken cancel
    )
    {
        using var use = session.Use();
        if (version.Kept is { } kept)
        {
            return await session
                .Services.Store.DeleteKeptAsync(kept, session.Reference, null, cancel)
                .ConfigureAwait(false);
        }
        // Not left to the end of the session, which would give it to others in the middle.
        using var slot = version.TakeSlot();
        return slot is not null && Remove(slot);
    }

    /// <summary>
    /// Opens a recovery file with a password. For one that <see cref="FindAsync"/> does not report, because
    /// its database was saved with another key since, or cannot be opened itself.
    /// </summary>
    /// <param name="services">What the session works with.</param>
    /// <param name="orphan">One of <see cref="RecoveryFolder.FindOrphans"/>.</param>
    /// <param name="unknownPlace">
    /// The place of the session when the file does not tell its own, or tells one of another system.
    /// </param>
    /// <param name="password">The password or null; the caller keeps and disposes it.</param>
    /// <param name="keyFile">The key file or null.</param>
    /// <param name="limits">The most the key derivation may cost.</param>
    /// <param name="usesNetwork">
    /// Whether the user has agreed to the place on another computer that the file names. Without it the result
    /// is <see cref="SessionResult.OnNetwork"/> for such a file.
    /// </param>
    /// <param name="cancel">Ends the work.</param>
    /// <exception cref="ArgumentException">The services have no folder for recovery files.</exception>
    public static async Task<SessionResult> OpenAsync(
        DatabaseServices services,
        RecoveryOrphan orphan,
        DatabaseReference unknownPlace,
        SecretText? password,
        SteadyFile? keyFile,
        KeyDerivationLimits limits,
        bool usesNetwork,
        CancellationToken cancel
    )
    {
        var folder = services.Recovery
            ?? throw new ArgumentException("No recovery folder.", nameof(services));
#pragma warning disable CA2000 // Disposed below, or by the session.
        var slot = folder.Take(orphan, out var reason);
#pragma warning restore CA2000
        if (slot is null)
        {
            return new SessionResult.NotLoaded(
                reason switch
                {
                    null => LoadError.Missing,
                    SkipReason.InUse => LoadError.Busy,
                    SkipReason.NoAccess => LoadError.NoAccess,
                    _ => LoadError.Unreadable,
                }
            );
        }
        SessionResult? result = null;
        try
        {
            using var content = await ReadAsync(slot, cancel).ConfigureAwait(false);
            if (content is null)
            {
                return new SessionResult.NotLoaded(LoadError.Unreadable);
            }
            using var keyBytes = await SessionKey
                .ReadFileAsync(keyFile, cancel)
                .ConfigureAwait(false);
            if (keyFile is not null && keyBytes is null)
            {
                return new SessionResult.NoKeyFile();
            }
            using var file = content.OpenRead();
#pragma warning disable CA2000 // The caller keeps the password.
            var opened = services.Reader.Open(
                file,
                SessionKey.Join(password, keyBytes),
                limits,
                cancel
            );
#pragma warning restore CA2000
            return result = Start(opened, (database, key) =>
            {
                var (place, stamp) = RecoveryNote.Take(services.Store, database)?.Place
                    ?? (unknownPlace, services.Store.UnknownVersion(unknownPlace));
                if (!usesNetwork && place != unknownPlace && services.Store.IsOnNetwork(place))
                {
                    return new SessionResult.OnNetwork(place);
                }
                // With another password since, a save would silently bring the old one back.
                stamp = IsKeyOf(services, place, key, cancel)
                    ? services.Store.Locate(place, stamp)
                    : services.Store.UnknownVersion(place);
                return new SessionResult.Opened(
                    new(services, place, database, key, stamp, slot, isSaved: false)
                );
            });
        }
        finally
        {
            if (result is not SessionResult.Opened)
            {
                slot.Dispose();
            }
        }
    }

    /// <summary>Deletes a recovery file; false when it stays or can still be there.</summary>
    internal static bool Remove(RecoverySlot slot)
    {
        try
        {
            return slot.Remove();
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            // The user can try again.
            return false;
        }
    }

    /// <summary>
    /// The content of the database file, or null when that is not known: the session has edits, or one runs.
    /// </summary>
    internal static IOpenDatabase? Present(SessionState state)
    {
        var copy = state.Database.Snapshot([]);
        // Asked after the copy was made: an edit counts up before it ends.
        if (copy is null || state.HasUnsavedChanges)
        {
            copy?.Dispose();
            return null;
        }
        copy.TakeNote()?.Dispose();
        return copy;
    }

    private static async Task<SessionResult> StartAsync(
        DatabaseSession session,
        UnsavedVersion version,
        CancellationToken cancel
    )
    {
        var services = session.Services;
        using var content = await ReadAsync(services, version, cancel).ConfigureAwait(false);
        if (content is null)
        {
            return new SessionResult.NotLoaded(LoadError.Unreadable);
        }
        using var file = content.OpenRead();
        return Start(services.Reader.Open(file, session.State.Key, cancel), (database, key) =>
        {
            // The drive can hang at the questions below, past the end of the session.
            using var held = session.State.Hold(key, database);
            DatabaseStamp stamp;
            if (version.Kept is { } kept)
            {
                // Anybody can put a file beside the database, so its note says nothing.
                database.TakeNote()?.Dispose();
                stamp = kept.Stamp;
            }
            else
            {
                stamp = RecoveryNote.Take(services.Store, database, session.State)?.Place
                    is (_, var noted)
                    ? services.Store.Locate(session.Reference, noted)
                    : services.Store.UnknownVersion(session.Reference);
            }
            return new SessionResult.Opened(
                new(
                    services,
                    session.Reference,
                    database,
                    key,
                    stamp,
                    version.TakeSlot(),
                    isSaved: false
                )
            );
        });
    }

    /// <summary>Makes a session of what was opened, and clears it when there is none.</summary>
    private static SessionResult Start(
        OpenResult opened,
        Func<IOpenDatabase, DerivedKey, SessionResult> make
    )
    {
        SessionResult result = new SessionResult.NotOpened(opened);
        if (opened is not OpenResult.Opened(var database, var key))
        {
            return result;
        }
        try
        {
            return result = make(database, key);
        }
        finally
        {
            if (result is not SessionResult.Opened)
            {
                key.Dispose();
                database.Dispose();
            }
        }
    }

    private static void Undo(SessionResult result) =>
        (result as SessionResult.Opened)?.Session.Dispose();

    /// <summary>Whether a key opens the database in its place now.</summary>
    private static bool IsKeyOf(
        DatabaseServices services,
        DatabaseReference place,
        DerivedKey key,
        CancellationToken cancel
    )
    {
        try
        {
            using var start = services.Store.OpenStart(place);
            return services.Reader.Fits(start, key, cancel) == KeyFit.Fits;
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            // The save asks then.
            return false;
        }
    }

    private static async Task<SteadyContent?> ReadAsync(
        DatabaseServices services,
        UnsavedVersion version,
        CancellationToken cancel
    )
    {
        if (version.Kept is { } kept)
        {
            var loaded = await services
                .Store.OpenAsync(kept.Database, cancel)
                .ConfigureAwait(false);
            return (loaded as LoadResult.Loaded)?.Content;
        }
        return version.Slot is { } slot
            ? await ReadAsync(slot, cancel).ConfigureAwait(false)
            : null;
    }

    private static async Task<SteadyContent?> ReadAsync(RecoverySlot slot, CancellationToken cancel)
    {
        try
        {
            return await slot.ReadAsync(cancel).ConfigureAwait(false);
        }
        catch (Exception e) when (e is InvalidDataException || LocalTarget.IsOfDrive(e))
        {
            // It stays for another time.
            return null;
        }
    }
}
