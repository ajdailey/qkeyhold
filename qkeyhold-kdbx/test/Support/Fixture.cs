using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>The databases of real clients. <c>docs/fixtures.md</c> lists them.</summary>
internal static class Fixture
{
    /// <summary>The mock password of the fixtures.</summary>
    internal const string Password = "mock-password";

    internal const string KeyFile = "key-xml2.keyx";

    private static readonly string _folder = Path.Combine(AppContext.BaseDirectory, "data");

    /// <summary>The databases in the folder.</summary>
    internal static IEnumerable<string> Names =>
        Directory.GetFiles(_folder, "*.kdbx").Select(path => Path.GetFileName(path));

    internal static byte[] Read(string name) => File.ReadAllBytes(Path.Combine(_folder, name));

    /// <summary>Credentials made of a mock password and the name of a key file, or null.</summary>
    internal static DatabaseCredentials Credentials(string? password, string? keyFile = null) =>
#pragma warning disable CA2000 // The credentials dispose their parts.
        new(
            password is null ? null : new SecretText(password),
            keyFile is null ? null : new SecretBytes(Read(keyFile))
        );
#pragma warning restore CA2000

    /// <summary>Opens a database that must open.</summary>
    internal static KdbxDatabase Open(string name, string? password, string? keyFile = null)
    {
        using var credentials = Credentials(password, keyFile);
        return Opened(Open(Read(name), credentials));
    }

    /// <summary>The database of a file that must have opened, without the key.</summary>
    internal static KdbxDatabase Opened(OpenResult result)
    {
        var opened = Assert.IsType<OpenResult.Opened>(result);
        opened.Key.Dispose();
        return Assert.IsType<KdbxDatabase>(opened.Database);
    }

    internal static OpenResult Open(byte[] file, DatabaseCredentials credentials) =>
        Open(file, credentials, new KdbxReader());

    internal static OpenResult Open(
        byte[] file,
        DatabaseCredentials credentials,
        KdbxReader reader
    ) =>
        reader.Open(
            new MemoryStream(file),
            credentials,
            KeyDerivationLimits.Default,
            TestContext.Current.CancellationToken
        );

    /// <summary>Returns the error of a file that must not open.</summary>
    internal static DatabaseError Refusal(byte[] file, string? password = Password)
    {
        using var credentials = Credentials(password);
        return Assert.IsType<OpenResult.Refused>(Open(file, credentials)).Error;
    }

    /// <summary>A copy of a mock value.</summary>
    internal static byte[] Bytes(this SecretValue value) => value.Read(bytes => bytes.ToArray());

    /// <summary>The text of a mock value. Only a test may make a string of one.</summary>
    internal static string Text(this SecretValue? value)
    {
        using var text = Assert.IsType<SecretValue>(value).ToText();
        return text.Span[..].ToString();
    }
}
