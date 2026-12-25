using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>Settings, cost and version of the files.</summary>
public sealed class WriteSettingsTests
{
    [Fact]
    public void A_database_for_reading_only_is_refused()
    {
        using var database = MockDocument.Open(
            MockFile.Version4(MockFile.Wrap("<IconID>x</IconID>"))
        );
        using var key = Saved.Key();

        var (result, file) = Saved.Write(database, key);

        Assert.Equal(new WriteResult.Refused(WriteError.ReadOnly), result);
        Assert.Empty(file);
    }

    [Fact]
    public void Version_3_is_converted_only_with_consent()
    {
        using var credentials = Fixture.Credentials(Fixture.Password);
        var opened = Assert.IsType<OpenResult.Opened>(
            Fixture.Open(Fixture.Read("keepass-31-aes-aeskdf-password.kdbx"), credentials)
        );
        using var database = Assert.IsType<KdbxDatabase>(opened.Database);
        using var old = opened.Key;
        Assert.Equal(
            new WriteResult.Refused(WriteError.OldVersion),
            Saved.Write(database, old).Result
        );

        // The key derivation of the file, then Argon2 in its place.
        using var argon = Saved.Key(Argon2(0x13));
        foreach (var key in (DerivedKey[])[old, argon])
        {
            var (result, file) = Saved.Write(database, key, converts: true);
            var header = Assert.IsType<WriteResult.Written>(result).Header;
            Assert.Equal((4, 0, key.Cost), (header.Major, header.Minor, header.KeyDerivation));
            using var again = Fixture.Opened(Fixture.Open(file, credentials));
            MockContent.Check(again, isKeePassXc: false, is4: false);
            // Once the new file is the database's, the question is answered.
            database.MarkSaved(header);
            Assert.IsType<WriteResult.Written>(Saved.Write(database, key).Result);
        }
    }

    [Theory]
    [InlineData(KeyDerivationFunction.Argon2d, 0, 65536, 1, 0x13)]
    [InlineData(KeyDerivationFunction.Argon2id, 1, 8191, 1, 0x13)]
    [InlineData(KeyDerivationFunction.Argon2id, 1, 65536, 0, 0x13)]
    [InlineData(KeyDerivationFunction.Argon2id, 1, 65536, 9, 0x13)]
    [InlineData(KeyDerivationFunction.Argon2id, 1, 65536, 1, 0x12)]
    [InlineData(KeyDerivationFunction.Argon2id, 1, 1L << 35, 1, 0x13)]
    public void A_cost_outside_of_the_format_is_refused(
        KeyDerivationFunction function,
        ulong passes,
        ulong memory,
        uint lanes,
        uint version
    )
    {
        using var credentials = Fixture.Credentials(Fixture.Password);
        var cost = new KeyDerivationCost(function, passes, memory, lanes)
        {
            Argon2Version = version,
        };

        Assert.Equal(
            new DeriveResult.Refused(DatabaseError.UnsupportedKeyDerivation),
            new KdbxWriter().DeriveKey(credentials, cost, TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public void Missing_credentials_give_no_key()
    {
        using var none = Fixture.Credentials(null);
        Assert.Equal(
            new DeriveResult.Refused(DatabaseError.NoCredentials),
            new KdbxWriter().DeriveKey(none, Argon2(0x13), TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public void Both_versions_of_Argon2_are_written()
    {
        using var database = Mock.New();
        using var credentials = Fixture.Credentials(Fixture.Password);
        foreach (var version in (uint[])[0x10, 0x13])
        {
            using var key = Saved.Key(Argon2(version));
            var file = Saved.Write(database, key).File;
            using var again = Fixture.Opened(Fixture.Open(file, credentials));
            Assert.Equal(Argon2(version), again.Header.KeyDerivation);
        }
    }

    [Fact]
    public void A_new_database_has_the_settings_of_the_caller()
    {
        var settings = Mock.Settings with
        {
            Header = Mock.Settings.Header with { Minor = 1, Cipher = DatabaseCipher.ChaCha20 },
            HasRecycleBin = false,
        };
        using var database = Assert.IsType<KdbxDatabase>(new KdbxWriter().Create(settings));

        using var again = Saved.Reopened(database);

        Assert.Equal(new DatabaseContents(1, 0, 0, 0), again.Contents);
        Assert.Equal((4, 1), (again.Header.Major, again.Header.Minor));
        Assert.Equal(
            (DatabaseCipher.ChaCha20, true),
            (again.Header.Cipher, again.Header.IsCompressed)
        );
        Assert.Equal(("Mock", "Root"), (again.Meta.DatabaseName, again.Root.Group.Name));
        Assert.Equal((10, 1000L), (again.Meta.HistoryMaxItems, again.Meta.HistoryMaxSize));
        Assert.Equal(false, again.Meta.RecycleBinEnabled);
        Assert.NotEqual(Guid.Empty, again.Root.Group.Id);
        Assert.Empty(ModelComparison.Differences(database, again));
    }

    [Fact]
    public void Settings_outside_of_the_format_are_refused()
    {
        var good = Mock.Settings;
        foreach (
            var bad in (NewDatabase[])
                [
                    good with
                    {
                        Header = good.Header with { Major = 3, Minor = 1 },
                    },
                    good with
                    {
                        Header = good.Header with { Minor = 2 },
                    },
                    good with
                    {
                        Header = good.Header with { Cipher = (DatabaseCipher)9 },
                    },
                    good with
                    {
                        Header = good.Header with
                        {
                            KeyDerivation = new((KeyDerivationFunction)9, 1, 65536, 1),
                        },
                    },
                    good with
                    {
                        Name = "\0",
                    },
                    good with
                    {
                        RootGroupName = "\ud800",
                    },
                    good with
                    {
                        HistoryMaxItems = -2,
                    },
                    good with
                    {
                        HistoryMaxSize = -2,
                    },
                ]
        )
        {
            Assert.Throws<ArgumentException>(() => new KdbxWriter().Create(bad));
        }
    }

    private static KeyDerivationCost Argon2(uint version) =>
        new(KeyDerivationFunction.Argon2id, 1, 65536, 1) { Argon2Version = version };

    /// <summary>What another client could not open, or nobody at all.</summary>
    [Theory]
    [InlineData(KeyDerivationFunction.AesKdf, 0)]
    [InlineData(KeyDerivationFunction.AesKdf, int.MaxValue)]
    [InlineData(KeyDerivationFunction.Argon2id, int.MaxValue)]
    [InlineData((KeyDerivationFunction)9, 1)]
    public void A_cost_no_other_program_takes_is_refused(
        KeyDerivationFunction function,
        ulong passes
    )
    {
        using var credentials = Fixture.Credentials(Fixture.Password);
        var cost = new KeyDerivationCost(
            function,
            passes,
            function == KeyDerivationFunction.AesKdf ? 0UL : 65536,
            1
        );
        // A refusal is there before any work, so the cancel never counts.
        using var cancel = new CancellationTokenSource(TestSettings.Bound);
        Assert.Equal(
            new DeriveResult.Refused(DatabaseError.UnsupportedKeyDerivation),
            new KdbxWriter().DeriveKey(credentials, cost, cancel.Token)
        );
    }

    /// <summary>A file with such a value would open nowhere, so nothing is written.</summary>
    [Fact]
    public void An_undefined_setting_is_not_written()
    {
        using var database = Mock.New();
        var aes = Mock.Settings.Header.KeyDerivation;
        foreach (
            var (cost, length, salt) in (List<(KeyDerivationCost, int, int)>)
                [
                    (aes with { Function = (KeyDerivationFunction)9 }, 32, 32),
                    (aes, 31, 32),
                    (aes, 32, 31),
                    (Argon2(0x13), 32, 7),
                    (Argon2(0x12), 32, 32),
                    (Argon2(0x13) with { Passes = 0 }, 32, 32),
                ]
        )
        {
            using var bytes = new SecretBytes(length);
            using var key = new DerivedKey(bytes, cost, new byte[salt]);
            RefusesKey(database, key);
        }

        using var good = Saved.Key();
        database.MarkSaved(database.Header with { Cipher = (DatabaseCipher)9 });
        RefusesKey(database, good);

        static void RefusesKey(KdbxDatabase database, DerivedKey key)
        {
            using var target = new MemoryStream();
            Assert.Throws<ArgumentException>(() =>
                new KdbxWriter().Write(
                    database,
                    target,
                    key,
                    false,
                    TestContext.Current.CancellationToken
                )
            );
            Assert.Equal(0, target.Length);
        }
    }

    /// <summary>What the user decided. A change here changes every new database.</summary>
    [Fact]
    public void A_new_database_has_the_default_settings()
    {
        var header = NewDatabase.DefaultHeader;
        Assert.Equal(
            (4, 0, DatabaseCipher.Aes256, true),
            (header.Major, header.Minor, header.Cipher, header.IsCompressed)
        );
        Assert.Equal(
            new KeyDerivationCost(KeyDerivationFunction.Argon2id, 10, 64 << 20, 2)
            {
                Argon2Version = 0x13,
            },
            header.KeyDerivation
        );
        // It opens without a question.
        Assert.True(KeyDerivationLimits.Default.Allow(header.KeyDerivation));

        using var database = Assert.IsType<KdbxDatabase>(
            new KdbxWriter().Create(Mock.Settings with { Header = header })
        );
        using var key = Saved.Key(header.KeyDerivation);
        // By the key: a second derivation at this cost takes seconds.
        using var file = new MemoryStream(Saved.Write(database, key).File);
        using var again = Fixture.Opened(
            new KdbxReader().Open(file, key, TestContext.Current.CancellationToken)
        );
        Assert.Equal(header, again.Header);
    }
}
