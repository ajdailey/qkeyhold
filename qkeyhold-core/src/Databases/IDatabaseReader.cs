namespace QKeyhold.Core.Databases;

/// <summary>
/// Reads databases. The methods block until they are done, those with credentials for seconds: call
/// them from a worker. An <see cref="IOException"/> of the stream passes through; no other
/// exception leaves them for what a file holds. Instances hold no state, so calls may overlap.
/// </summary>
public interface IDatabaseReader
{
    /// <summary>
    /// Reads what a file says about itself without a key. Nobody has authenticated it: an attacker
    /// can write anything there.
    /// </summary>
    /// <param name="file">The file from its start; it is read once and left open.</param>
    /// <param name="cancel">Ends the work; <see cref="OperationCanceledException"/> follows.</param>
    /// <returns>An <see cref="InspectResult.Header"/> or <see cref="InspectResult.Refused"/>.</returns>
    InspectResult Inspect(Stream file, CancellationToken cancel);

    /// <summary>
    /// Tells whether a file starts like a database of any version, older formats included, without
    /// keeping a copy of its bytes.
    /// </summary>
    /// <param name="file">The file, or at least its first 8 bytes.</param>
    bool IsDatabase(ReadOnlySpan<byte> file);

    /// <summary>Opens a database.</summary>
    /// <param name="file">The file from its start; it is read once and left open.</param>
    /// <param name="credentials">At least one part; the caller keeps and disposes them.</param>
    /// <param name="limits">The most the key derivation may cost.</param>
    /// <param name="cancel">Ends the work; <see cref="OperationCanceledException"/> follows.</param>
    OpenResult Open(
        Stream file,
        DatabaseCredentials credentials,
        KeyDerivationLimits limits,
        CancellationToken cancel
    );

    /// <summary>
    /// Opens a database with a key that was derived before, so without a key derivation. Salt and cost of
    /// the file have to be those of the key, or the result is <see cref="DatabaseError.WrongKey"/>.
    /// </summary>
    /// <param name="file">The file from its start; it is read once and left open.</param>
    /// <param name="key">The caller keeps it; the result has a copy.</param>
    /// <param name="cancel">Ends the work; <see cref="OperationCanceledException"/> follows.</param>
    /// <returns>Never <see cref="OpenResult.OverLimit"/>.</returns>
    /// <exception cref="ObjectDisposedException">The key was disposed.</exception>
    OpenResult Open(Stream file, DerivedKey key, CancellationToken cancel);

    /// <summary>
    /// Tells by the start of a file whether a key opens it, before the file is worth reading whole.
    /// </summary>
    /// <param name="file">The file from its start; it is left open.</param>
    /// <param name="key">The caller keeps it.</param>
    /// <param name="cancel">Ends the work; <see cref="OperationCanceledException"/> follows.</param>
    /// <exception cref="ObjectDisposedException">The key was disposed.</exception>
    KeyFit Fits(Stream file, DerivedKey key, CancellationToken cancel);

    /// <summary>Tells whether credentials give a key, by a key derivation with its salt and cost.</summary>
    /// <param name="credentials">At least one part; the caller keeps and disposes them.</param>
    /// <param name="key">The key.</param>
    /// <param name="cancel">Ends the work; <see cref="OperationCanceledException"/> follows.</param>
    /// <returns>Null when they do, else why not.</returns>
    /// <exception cref="ObjectDisposedException">The key was disposed.</exception>
    DatabaseError? Check(DatabaseCredentials credentials, DerivedKey key, CancellationToken cancel);
}

/// <summary>What the start of a file tells about a key.</summary>
public enum KeyFit
{
    /// <summary>It has another key, or a format this program does not open.</summary>
    Other,

    /// <summary>It is no start of a database, or was changed, so nobody can tell its key.</summary>
    Damaged,

    /// <summary>The key opens it. What follows can be damaged.</summary>
    Fits,
}
