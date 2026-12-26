namespace QKeyhold.Core.Databases;

/// <summary>
/// Creates and writes databases. <see cref="DeriveKey"/> and <see cref="Write"/> block until they are
/// done, the first for seconds: call them from a worker. Instances hold no state, so calls may
/// overlap, but not two on one database.
/// </summary>
public interface IDatabaseWriter
{
    /// <summary>Creates a database in memory, with a root group and nothing else.</summary>
    /// <param name="settings">Its settings.</param>
    /// <returns>The receiver disposes it.</returns>
    /// <exception cref="ArgumentException">
    /// A setting is outside of what the format has, or a name holds a character it cannot store.
    /// </exception>
    IOpenDatabase Create(NewDatabase settings);

    /// <summary>
    /// Derives a key with a new random salt: for a new database, a changed password or another cost.
    /// </summary>
    /// <param name="credentials">At least one part; the caller keeps and disposes them.</param>
    /// <param name="cost">
    /// The function and what it may cost. One that other programs refuse is
    /// <see cref="DatabaseError.UnsupportedKeyDerivation"/>. <see cref="KeyDerivationLimits"/> do not apply
    /// here: the caller checks them first, as <see cref="DatabaseSession"/> does.
    /// </param>
    /// <param name="cancel">Ends the work; <see cref="OperationCanceledException"/> follows.</param>
    DeriveResult DeriveKey(
        DatabaseCredentials credentials,
        KeyDerivationCost cost,
        CancellationToken cancel
    );

    /// <summary>
    /// Writes a database with new random values around the key. A <see cref="WriteResult.Written"/>
    /// means that <see cref="IDatabaseReader.Open(Stream, DatabaseCredentials, KeyDerivationLimits, CancellationToken)"/> takes the file under the limits of this program. After
    /// anything else, an exception included, the caller discards the target: it can hold nothing, a part,
    /// or a whole file whose last step failed.
    /// </summary>
    /// <param name="database">A database of the same format; nothing in it changes.</param>
    /// <param name="target">Receives the file and stays open; it is flushed, not to the disk.</param>
    /// <param name="key">Function, cost and salt of the file are those of this key.</param>
    /// <param name="convertsOldVersion">
    /// True when the user has agreed that a version this program does not write is written as a newer
    /// one.
    /// </param>
    /// <param name="cancel">Ends the work; <see cref="OperationCanceledException"/> follows.</param>
    /// <exception cref="ArgumentException">
    /// The key or a setting of the database is outside of what the format has. Nothing was written.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A target that is a file reached the size the system allows: .NET reports that limit so.
    /// </exception>
    /// <exception cref="IOException">The target failed.</exception>
    /// <exception cref="ObjectDisposedException">The key or the target was disposed.</exception>
    WriteResult Write(
        IOpenDatabase database,
        Stream target,
        DerivedKey key,
        bool convertsOldVersion,
        CancellationToken cancel
    );
}
