using System.Text;
using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>Databases of KeePass and KeePassXC, for each combination the format has.</summary>
public sealed class FixtureTests
{
    private static readonly string[] _clients = ["keepass", "keepassxc"];

    /// <summary>KDBX 3.1 has no other settings.</summary>
    private static readonly string[] _settings =
    [
        "31-aes-aeskdf",
        .. from version in (string[])["40", "41"]
        from cipher in (string[])["aes", "chacha"]
        from kdf in (string[])["aeskdf", "argon2d", "argon2id"]
        select $"{version}-{cipher}-{kdf}",
    ];

    public static TheoryData<string, string, string> Matrix { get; } =
    [
        .. from client in _clients
        from settings in _settings
        from credentials in (string[])["password", "keyfile", "both"]
        select new TheoryDataRow<string, string, string>(client, settings, credentials),
    ];

    public static TheoryData<string> Uncompressed { get; } =
    ["31-aes-aeskdf", "40-aes-argon2d", "40-chacha-argon2d", "41-aes-argon2d", "41-chacha-argon2d"];

    /// <summary>The files of KeePass that KeePassKit opened and saved.</summary>
    public static TheoryData<string> SavedByKeePassKit { get; } =
    ["31-aes-aeskdf", "40-aes-argon2d", "41-aes-argon2id"];

    /// <summary>File, password and key file of the other databases.</summary>
    public static TheoryData<string, string?, string?> Special { get; } =
        new()
        {
            { "keepass-argon2d-v10.kdbx", Fixture.Password, null },
            { "keepass-argon2id-v10.kdbx", Fixture.Password, null },
            { "keepass-argon2d-odd-lanes3.kdbx", Fixture.Password, null },
            { "keepass-key-raw.key.kdbx", null, "key-raw.key" },
            { "keepass-key-hex.key.kdbx", null, "key-hex.key" },
            { "keepass-key-xml1.key.kdbx", null, "key-xml1.key" },
            { "keepass-key-hashed.txt.kdbx", null, "key-hashed.txt" },
            { "keepass-unicode-password.kdbx", "mock-p\u00e4\u5bc6\U0001F600", null },
            { "keepass-empty-password.kdbx", "", null },
        };

    [Theory]
    [MemberData(nameof(Matrix))]
    public void A_database_of_a_client_is_read(string client, string settings, string credentials)
    {
        using var database = Fixture.Open(
            $"{client}-{settings}-{credentials}.kdbx",
            credentials == "keyfile" ? null : Fixture.Password,
            credentials == "password" ? null : Fixture.KeyFile
        );

        CheckHeader(database, settings);
        MockContent.Check(database, client == "keepassxc");
    }

    [Theory]
    [MemberData(nameof(Uncompressed))]
    public void An_uncompressed_database_is_read(string settings)
    {
        using var database = Fixture.Open($"keepass-{settings}-plain.kdbx", Fixture.Password);

        Assert.False(database.Header.IsCompressed);
        MockContent.Check(database, isKeePassXc: false);
    }

    [Theory]
    [MemberData(nameof(Special))]
    public void Other_versions_and_credentials_are_read(
        string name,
        string? password,
        string? keyFile
    )
    {
        using var database = Fixture.Open(name, password, keyFile);

        MockContent.Check(database, isKeePassXc: false);
    }

    [Fact]
    public void A_new_database_of_KeePassXC_is_read()
    {
        using var database = Fixture.Open("keepassxc-new.kdbx", Fixture.Password);

        Assert.Empty(database.ReadOnlyReasons);
        Assert.Equal(new DatabaseContents(1, 0, 0, 0), database.Contents);
    }

    /// <summary>It writes the group before of every group as an empty element. That is none, and no damage.</summary>
    [Theory]
    [MemberData(nameof(SavedByKeePassKit))]
    public void A_database_that_KeePassKit_saved_can_be_changed(string settings)
    {
        using var database = Fixture.Open($"keepasskit-{settings}-password.kdbx", Fixture.Password);

        Assert.Empty(database.ReadOnlyReasons);
        Assert.Equal(new DatabaseContents(6, 4, 2, 3), database.Contents);
        CheckHeader(database, settings);
        Assert.All(database.Root.Group.WithGroups(), group =>
        {
            Assert.Null(group.PreviousParentGroup);
            Assert.Empty(group.UnknownElements);
        });
        using var again = Saved.Reopened(database);
        Assert.Empty(ModelComparison.Differences(database, again));
    }

    /// <summary>Its new database has no time of the master key either.</summary>
    [Fact]
    public void A_new_database_of_KeePassKit_can_be_changed()
    {
        using var database = Fixture.Open("keepasskit-new.kdbx", Fixture.Password);

        Assert.Empty(database.ReadOnlyReasons);
        Assert.Null(database.Meta.MasterKeyChanged);
        Assert.Empty(database.Meta.UnknownElements);
        Assert.Equal(new DatabaseContents(6, 0, 0, 0), database.Contents);
        using var again = Saved.Reopened(database);
        Assert.Empty(ModelComparison.Differences(database, again));
    }

    /// <summary>A client writes these without a text for what it does not know. Nothing is written for them.</summary>
    [Theory]
    [InlineData("", "<PreviousParentGroup/>")]
    [InlineData("", "<PreviousParentGroup></PreviousParentGroup>")]
    [InlineData("", "<Entry><UUID>AgAAAAAAAAAAAAAAAAAAAA==</UUID><PreviousParentGroup/></Entry>")]
    [InlineData("<MasterKeyChanged/>", "")]
    public void An_empty_value_of_a_client_is_none(string meta, string group)
    {
        using var database = MockDocument.Open(MockFile.Version4(MockFile.Wrap(group, meta)));

        Assert.Empty(database.ReadOnlyReasons);
        Assert.Empty(database.Meta.UnknownElements);
        Assert.Empty(database.Root.Group.UnknownElements);
        Assert.All(database.Root.Group.Entries, entry => Assert.Empty(entry.UnknownElements));
        using var key = Saved.Key();
        var document = Encoding.UTF8.GetString(
            Decoded.Content(Saved.Write(database, key).File, key.Key.Span)
        );
        Assert.DoesNotContain("PreviousParentGroup", document, StringComparison.Ordinal);
        Assert.DoesNotContain("MasterKeyChanged", document, StringComparison.Ordinal);
    }

    /// <summary>A file nobody reads would pass for a tested one.</summary>
    [Fact]
    public void Every_fixture_has_a_test() =>
        Assert.Equal(
            Matrix
                .Select(row => $"{row.Data.Item1}-{row.Data.Item2}-{row.Data.Item3}.kdbx")
                .Concat(Uncompressed.Select(row => $"keepass-{row.Data}-plain.kdbx"))
                .Concat(Special.Select(row => row.Data.Item1))
                .Concat(SavedByKeePassKit.Select(row => $"keepasskit-{row.Data}-password.kdbx"))
                .Append("keepassxc-new.kdbx")
                .Append("keepasskit-new.kdbx")
                .Order(StringComparer.Ordinal),
            Fixture.Names.Order(StringComparer.Ordinal)
        );

    [Fact]
    public void The_public_data_of_other_programs_is_kept()
    {
        using var database = Fixture.Open("keepass-40-aes-aeskdf-password.kdbx", Fixture.Password);

        var data = database.FileHeader.PublicCustomData!;
        Assert.Equal(7U, data.GetUInt32("Mock_UInt32"));
        Assert.Equal([1, 2], data.GetBytes("Mock_Bytes")!.Value.ToArray());
        Assert.Equal(
            [
                VariantType.Boolean,
                VariantType.Bytes,
                VariantType.Signed64,
                VariantType.Text,
                VariantType.Unsigned32,
            ],
            data.Items.OrderBy(item => item.Name, StringComparer.Ordinal).Select(item => item.Type)
        );
    }

    [Fact]
    public void Inspecting_a_file_needs_no_key()
    {
        var header = Assert.IsType<InspectResult.Header>(
            Engine
                .Reader()
                .Inspect(
                    new MemoryStream(Fixture.Read("keepass-41-chacha-argon2id-both.kdbx")),
                    TestContext.Current.CancellationToken
                )
        );

        Assert.Equal(
            new DatabaseHeader(
                4,
                1,
                DatabaseCipher.ChaCha20,
                true,
                new KeyDerivationCost(KeyDerivationFunction.Argon2id, 2, 262144, 2)
            ),
            header.Value
        );
    }

    private static void CheckHeader(KdbxDatabase database, string settings)
    {
        var cost = database.Header.KeyDerivation;
        Assert.Equal(
            settings,
            string.Join(
                '-',
                $"{database.Header.Major}{database.Header.Minor}",
                database.Header.Cipher == DatabaseCipher.Aes256 ? "aes" : "chacha",
                cost.Function.ToString().ToLowerInvariant()
            )
        );
        Assert.True(database.Header.IsCompressed);
        Assert.Equal(
            database.Header.Major == 3 ? InnerCipherKind.Salsa20 : InnerCipherKind.ChaCha20,
            database.InnerCipher
        );
        Assert.Equal(cost.Function == KeyDerivationFunction.AesKdf ? 5003UL : 2UL, cost.Passes);
    }
}
