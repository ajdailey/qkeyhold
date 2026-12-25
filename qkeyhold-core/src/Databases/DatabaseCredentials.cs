using QKeyhold.Core.Security;

namespace QKeyhold.Core.Databases;

/// <summary>What opens a database. Disposing it clears both parts.</summary>
/// <param name="password">
/// The password, or null when the database has none. An empty password is a password.
/// </param>
/// <param name="keyFile">The whole content of the key file, or null.</param>
public sealed class DatabaseCredentials(SecretText? password, SecretBytes? keyFile) : IDisposable
{
    /// <summary>The password.</summary>
    public SecretText? Password { get; } = password;

    /// <summary>The content of the key file.</summary>
    public SecretBytes? KeyFile { get; } = keyFile;

    /// <summary>Clears both parts.</summary>
    public void Dispose()
    {
        Password?.Dispose();
        KeyFile?.Dispose();
    }
}
