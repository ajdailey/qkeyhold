using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>Writes databases to memory and opens the result.</summary>
internal static class Saved
{
    /// <summary>A key of one round of AES-KDF for <see cref="Fixture.Password"/>.</summary>
    internal static DerivedKey Key(string password = Fixture.Password) =>
        Key(new KeyDerivationCost(KeyDerivationFunction.AesKdf, 1, 0, 1), password);

    internal static DerivedKey Key(KeyDerivationCost cost, string password = Fixture.Password)
    {
        using var credentials = Fixture.Credentials(password);
        return Assert
            .IsType<DeriveResult.Derived>(
                new KdbxWriter().DeriveKey(credentials, cost, TestContext.Current.CancellationToken)
            )
            .Key;
    }

    internal static (WriteResult Result, byte[] File) Write(
        KdbxDatabase database,
        DerivedKey key,
        bool converts = false,
        KdbxWriter? writer = null
    )
    {
        using var target = new MemoryStream();
        var result = (writer ?? new KdbxWriter()).Write(
            database,
            target,
            key,
            converts,
            TestContext.Current.CancellationToken
        );
        return (result, target.ToArray());
    }

    /// <summary>Writes a database that must be written, with a cheap key of its own.</summary>
    internal static byte[] File(KdbxDatabase database, KdbxWriter? writer = null)
    {
        using var key = Key();
        var (result, file) = Write(database, key, converts: true, writer);
        Assert.IsType<WriteResult.Written>(result);
        return file;
    }

    /// <summary>Writes a database and opens it again.</summary>
    internal static KdbxDatabase Reopened(KdbxDatabase database, KdbxWriter? writer = null) =>
        MockDocument.Open(File(database, writer));

    /// <summary>Writes a database that must be refused.</summary>
    internal static WriteError Refusal(KdbxDatabase database, KdbxWriter? writer = null)
    {
        using var key = Key();
        return Assert
            .IsType<WriteResult.Refused>(Write(database, key, converts: false, writer).Result)
            .Error;
    }

    /// <summary>
    /// Writes a database under limits. True when it was written, which means that it opens under the same
    /// limits as it was.
    /// </summary>
    internal static bool Fits(KdbxDatabase database, KdbxLimits limits)
    {
        using var key = Key();
        var (result, file) = Write(database, key, converts: false, Mock.Writer(limits));
        if (result is not WriteResult.Written)
        {
            Assert.Equal(new WriteResult.Refused(WriteError.TooLarge), result);
            return false;
        }
        using var credentials = Fixture.Credentials(Fixture.Password);
        using var again = Fixture.Opened(Fixture.Open(file, credentials, new KdbxReader(limits)));
        Assert.Empty(ModelComparison.Differences(database, again));
        return true;
    }
}
