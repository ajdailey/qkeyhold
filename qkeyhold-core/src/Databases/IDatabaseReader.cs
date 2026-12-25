namespace QKeyhold.Core.Databases;

/// <summary>
/// Reads databases. Both methods block until they are done, <see cref="Open"/> for seconds: call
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
}
