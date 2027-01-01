using QKeyhold.Core.IO;
using QKeyhold.Core.Security;

namespace QKeyhold.Core.Databases;

/// <summary>The parts of a key as a session gets them.</summary>
internal static class SessionKey
{
    /// <summary>The user chose the cost of the file that is read back.</summary>
    internal static KeyDerivationLimits AnyCost { get; } =
        new(ulong.MaxValue, ulong.MaxValue, ulong.MaxValue, uint.MaxValue);

    /// <summary>Joins both parts without taking them over, so nothing here disposes the result.</summary>
    internal static DatabaseCredentials Join(SecretText? password, SecretBytes? keyFile) =>
        new(password, keyFile);

    /// <summary>
    /// Opens a database with what the user gave. A key file and nothing typed can mean no password or an empty
    /// one, which give different keys: the key file counts alone first, and with an empty password only when
    /// that is refused as a wrong key. Each try derives a key within the limits.
    /// </summary>
    /// <param name="reader">Opens it.</param>
    /// <param name="content">The file.</param>
    /// <param name="password">The password, or null when nothing was typed; the caller keeps it.</param>
    /// <param name="keyFile">The content of the key file or null; the caller keeps it.</param>
    /// <param name="limits">The most a key derivation may cost.</param>
    /// <param name="cancel">Ends both tries.</param>
    /// <returns>The result of the last try.</returns>
    internal static OpenResult Open(
        IDatabaseReader reader,
        SteadyContent content,
        SecretText? password,
        SecretBytes? keyFile,
        KeyDerivationLimits limits,
        CancellationToken cancel
    )
    {
        var result = Try(password);
        // KDBX 3.1 does not tell a wrong key from a damaged file.
        if (
            password is null
            && keyFile is not null
            && result
                is OpenResult.Refused(DatabaseError.WrongKey or DatabaseError.WrongKeyOrDamaged)
        )
        {
            using var empty = new SecretText([]);
            result = Try(empty);
        }
        return result;

        OpenResult Try(SecretText? typed)
        {
            using var file = content.OpenRead();
            return reader.Open(file, Join(typed, keyFile), limits, cancel);
        }
    }

    /// <summary>Tells why a key file must not become part of a key, or null.</summary>
    internal static KeyChangeResult? Refuse(
        DatabaseServices services,
        SteadyFile? file,
        SecretBytes? content
    ) =>
        file is null ? null
        : content is null ? new KeyChangeResult.NoKeyFile()
        : services.Reader.IsDatabase(content.Span) ? new KeyChangeResult.KeyFileIsDatabase()
        : null;

    /// <summary>
    /// Tells that a new cost is too high, or returns null. Without the limits the system could end the
    /// program for lack of memory, and changes that are not saved would be lost.
    /// </summary>
    /// <param name="cost">The new cost, or null to keep the present one.</param>
    /// <param name="present">What the database has: it was accepted when that was opened.</param>
    internal static KeyChangeResult? Refuse(KeyDerivationCost? cost, KeyDerivationCost? present) =>
        cost is null || cost == present || KeyDerivationLimits.Default.Allow(cost)
            ? null
            : new KeyChangeResult.OverLimit(cost, KeyDerivationLimits.Default);

    /// <summary>
    /// Reads a key file; null when there is none to read, it cannot be read or is too long.
    /// </summary>
    internal static async Task<SecretBytes?> ReadFileAsync(
        SteadyFile? file,
        CancellationToken cancel
    )
    {
        if (file is null)
        {
            return null;
        }
        try
        {
            using var content = await file.ReadAsync(cancel).ConfigureAwait(false);
            return content.Length > DatabaseSession.LongestKeyFile
                ? null
                : new SecretBytes(content.Memory.Span);
        }
        catch (Exception e)
            when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // The caller asks for another file.
            return null;
        }
    }
}
