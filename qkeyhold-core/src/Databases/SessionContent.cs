using System.Security.Cryptography;
using QKeyhold.Core.IO;
using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Databases;

/// <summary>The database as one save writes and checks it, without an edit between the two.</summary>
/// <param name="services">Write and read it.</param>
/// <param name="database">The database.</param>
/// <param name="key">The key of the new version.</param>
/// <param name="credentials">What gives that key when it is a new one.</param>
/// <param name="keyFile">The key file in them, or null.</param>
/// <param name="convertsOldVersion">Whether KDBX 3.1 may become KDBX 4.</param>
/// <param name="closed">Ends the work with the content, but not a save after the check.</param>
internal sealed class SessionContent(
    DatabaseServices services,
    IOpenDatabase database,
    DerivedKey key,
    DatabaseCredentials? credentials,
    SteadyFile? keyFile,
    bool convertsOldVersion,
    CancellationToken closed
) : IStoredContent, IDisposable
{
    private readonly DatabaseHeader _before = database.Header;
    private IDisposable? _hold;

    /// <summary>The revision that was written.</summary>
    private long _revision;

    /// <summary>The version this wrote.</summary>
    /// <param name="stamp">Its stamp.</param>
    /// <param name="keyChanged">The time of the last change of the key before it.</param>
    internal SessionVersion Version(DatabaseStamp stamp, DateTime? keyChanged) =>
        new(stamp, key, Header!, _revision, keyChanged);

    /// <summary>The header of what was written.</summary>
    internal DatabaseHeader? Header { get; private set; }

    public bool ReplacesOldFormat => _before.Major < 4;

    /// <summary>Lets edits in again, also after a save that did not come to the check.</summary>
    public void Dispose()
    {
        _hold?.Dispose();
        _hold = null;
    }

    public WriteError? Write(Stream target, CancellationToken cancel)
    {
        Dispose();
        _hold = database.Hold();
        _revision = database.Revision;
        using var ends = Ends(cancel);
        var result = services.Writer.Write(database, target, key, convertsOldVersion, ends.Token);
        if (result is WriteResult.Written(var header, _))
        {
            Header = header;
            return null;
        }
        return ((WriteResult.Refused)result).Error;
    }

    /// <summary>
    /// A new key is checked by the password and the key file as it stands, not by the derived key: that
    /// shows that they open the file.
    /// </summary>
    public async Task<SaveError?> CheckAsync(Stream written, CancellationToken cancel)
    {
        using var ends = Ends(cancel);
        try
        {
            var error = await FindErrorAsync(written, ends.Token).ConfigureAwait(false);
            if (error is not null)
            {
                // The end of the session clears what is compared, which is no error of the file.
                closed.ThrowIfCancellationRequested();
            }
            return error;
        }
        catch (OutOfMemoryException)
        {
            // The result says it all; the old version stays.
            return SaveError.NotEnoughMemory;
        }
        finally
        {
            Dispose();
        }
    }

    /// <summary>
    /// The end of the session stops only this work with the content: a version that was checked still
    /// takes its place.
    /// </summary>
    private CancellationTokenSource Ends(CancellationToken cancel) =>
        CancellationTokenSource.CreateLinkedTokenSource(cancel, closed);

    private async Task<SaveError?> FindErrorAsync(Stream written, CancellationToken cancel)
    {
        if (keyFile is not null)
        {
            using var now = await SessionKey.ReadFileAsync(keyFile, cancel).ConfigureAwait(false);
            if (
                now is null
                || !CryptographicOperations.FixedTimeEquals(now.Span, credentials!.KeyFile!.Span)
            )
            {
                return SaveError.KeyFileChanged;
            }
        }
        var result = credentials is null
            ? services.Reader.Open(written, key, cancel)
            : services.Reader.Open(written, credentials, SessionKey.AnyCost, cancel);
        if (result is not OpenResult.Opened(var again, var found))
        {
            return result is OpenResult.Refused(DatabaseError.NotEnoughMemory)
                ? SaveError.NotEnoughMemory
                : SaveError.Incorrect;
        }
        using (found)
        using (again)
        {
            return
                again.Header == Header
                && IsAsAsked(again.Header)
                && again.ReadOnlyReasons.Count == 0
                && database.HasSameContent(again, cancel)
                ? null
                : SaveError.Incorrect;
        }
    }

    /// <summary>
    /// Compares with what the save was asked for: the report of the writer would repeat its defect.
    /// </summary>
    private bool IsAsAsked(DatabaseHeader header) =>
        (header.Cipher, header.IsCompressed, header.KeyDerivation)
            == (_before.Cipher, _before.IsCompressed, key.Cost)
        && (header.Major, header.Minor).CompareTo((_before.Major, _before.Minor)) >= 0;
}
