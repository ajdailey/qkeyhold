using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>What the start of a file tells about a derived key, without a key derivation.</summary>
public sealed class KeyFitTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("keepass-31-aes-aeskdf-password.kdbx")]
    [InlineData("keepass-40-chacha-argon2id-password.kdbx")]
    [InlineData("keepass-41-aes-argon2d-password.kdbx")]
    public void Only_the_key_of_the_file_fits(string name)
    {
        var file = Fixture.Read(name);
        using var key = KeyOf(file);
        using var stream = new MemoryStream(file);

        Assert.Equal(KeyFit.Fits, Engine.Reader().Fits(stream, key, Cancel));
        // The rest is not read, and so not checked.
        Assert.True(stream.Position < file.Length);

        // The same salt and cost, as after somebody copied the header.
        using var zeros = new SecretBytes(new byte[32]);
        using var wrong = new DerivedKey(zeros, key.Cost, key.Salt);
        Assert.Equal(KeyFit.Other, Fits(file, wrong));
        using var other = KeyOf(Fixture.Read("keepass-40-aes-argon2id-password.kdbx"));
        Assert.Equal(KeyFit.Other, Fits(file, other));
    }

    [Theory]
    [InlineData("keepass-31-aes-aeskdf-password.kdbx")]
    [InlineData("keepass-41-aes-argon2d-password.kdbx")]
    public void A_cut_start_is_damaged_and_another_file_is_none_of_ours(string name)
    {
        var file = Fixture.Read(name);
        using var key = KeyOf(file);

        // The signatures and the version are whole, and the header is not.
        for (var length = 12; length < 200; length++)
        {
            Assert.Equal(KeyFit.Damaged, Fits(file[..length], key));
        }
        Assert.Equal(KeyFit.Damaged, Fits(new byte[1_000], key));
        // A newer format than any known one.
        var newer = file.ToArray();
        newer[10] = 9;
        Assert.Equal(KeyFit.Other, Fits(newer, key));
    }

    private static KeyFit Fits(byte[] file, DerivedKey key) =>
        Engine.Reader().Fits(new MemoryStream(file), key, Cancel);

    private static DerivedKey KeyOf(byte[] file)
    {
        using var credentials = Fixture.Credentials(Fixture.Password);
        var opened = Assert.IsType<OpenResult.Opened>(Fixture.Open(file, credentials));
        opened.Database.Dispose();
        return opened.Key;
    }
}
