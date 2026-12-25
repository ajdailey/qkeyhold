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
