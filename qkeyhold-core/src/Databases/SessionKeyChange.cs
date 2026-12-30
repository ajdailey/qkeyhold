using QKeyhold.Core.IO;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Databases;

/// <summary>Saves the database of a session with another key.</summary>
/// <param name="services">What the session works with.</param>
/// <param name="state">The database and its key.</param>
/// <param name="saver">Saves it.</param>
/// <param name="recovery">Gets the new key as well.</param>
internal sealed class SessionKeyChange(
    DatabaseServices services,
    SessionState state,
    SessionSaver saver,
    SessionRecovery recovery
)
{
    /// <param name="password">The new or present password or null; the caller keeps it.</param>
    /// <param name="keyFile">The key file or null.</param>
    /// <param name="cost">The key derivation, or null for the present one.</param>
    /// <param name="isNewKey">False when password and key file have to be the present ones.</param>
    /// <param name="convertsOldVersion">Whether KDBX 3.1 may become KDBX 4.</param>
    /// <param name="cancel">Ends the work until the new version takes its place.</param>
    internal async Task<KeyChangeResult> RunAsync(
        SecretText? password,
        SteadyFile? keyFile,
        KeyDerivationCost? cost,
        bool isNewKey,
        bool convertsOldVersion,
        CancellationToken cancel
    )
    {
        using var ends = CancellationTokenSource.CreateLinkedTokenSource(cancel, state.Closed);
        try
        {
            if (await saver.SettleAsync(true, cancel).ConfigureAwait(false) is { } open)
            {
                return new KeyChangeResult.Unsettled(open);
            }
            using var keyBytes = await SessionKey
                .ReadFileAsync(keyFile, ends.Token)
                .ConfigureAwait(false);
            using var held = state.Hold(keyBytes is null ? [] : [keyBytes]);
            var refused = SessionKey.Refuse(cost, state.Key.Cost)
                ?? SessionKey.Refuse(services, keyFile, keyBytes);
            if (refused is not null)
            {
                return refused;
            }
#pragma warning disable CA2000 // The caller keeps the password, and the key file is disposed above.
            var credentials = SessionKey.Join(password, keyBytes);
#pragma warning restore CA2000
            if (!isNewKey && services.Reader.Check(credentials, state.Key, ends.Token) is { } wrong)
            {
                return new KeyChangeResult.Refused(wrong);
            }
            var result = services.Writer.DeriveKey(credentials, cost ?? state.Key.Cost, ends.Token);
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
        catch (Exception e) when (saver.IsEnd(e, cancel))
        {
            return new KeyChangeResult.Done(SessionSaver.Closed);
        }
    }

    /// <summary>
    /// Saves with another key, which the state takes over at once and clears after a failure. After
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
        var before = state.Database.KeyChanged;
        state.StartKeyChange(key, isNewKey ? DateTime.UtcNow : null);
        var isTaken = false;
        try
        {
            using var content = saver.Content(key, credentials, keyFile, convertsOldVersion);
            var saved = await saver.SaveAsync(content, before, cancel).ConfigureAwait(false);
            isTaken = saved is SaveResult.Saved or SaveResult.Unknown;
            if (!isTaken)
            {
                state.UndoKeyChange();
            }
            // Edits since the write of the save. No file may be left that opens with the old key.
            await recovery.WriteSurelyAsync(cancel).ConfigureAwait(false);
            return saved;
        }
        finally
        {
            if (!isTaken)
            {
                state.UndoKeyChange();
                recovery.Tidy();
            }
        }
    }
}
