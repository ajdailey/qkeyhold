using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using QKeyhold.Core.Cryptography;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Merging;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// Searches the memory of another process for the secrets of a mock database that it has opened, changed,
/// merged with another version, saved with a new password and closed. It shows what stays, but not every copy that was made: other
/// work can have written over one before the search. <see cref="KeyCopyTests"/> counts those.
/// </summary>
public sealed class KeyMemoryTests : IDisposable
{
    private static readonly KeyDerivationCost _cost = new(
        KeyDerivationFunction.Argon2id,
        2,
        16 << 20,
        2
    );

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>The other process; runs only when named, by the test below.</summary>
    [Fact(Explicit = true)]
    public Task Uses_a_database() => SearchedChild.RunAsync(() => Use(SearchedChild.Folder));

    [Theory]
    [InlineData(4, DatabaseCipher.Aes256, false)]
    [InlineData(4, DatabaseCipher.ChaCha20, true)]
    [InlineData(3, DatabaseCipher.Aes256, true)]
    public async Task A_closed_database_leaves_nothing(int major, DatabaseCipher cipher, bool isXml)
    {
        Assert.SkipUnless(
            OperatingSystem.IsLinux(),
            "Only Linux shows a program the memory of its child."
        );
        string[] passwords = [Password(), Password()];
        File.WriteAllLines(_folder.File("typed"), passwords.Select(Hide));
        var value = "mock value " + RandomNumberGenerator.GetHexString(16);
        var place = "/mock place/" + RandomNumberGenerator.GetHexString(16);
        File.WriteAllText(_folder.File("place"), Hide(place));
        var merged = "mock merged " + RandomNumberGenerator.GetHexString(16);
        File.WriteAllText(_folder.File("merged"), Hide(merged));
        var secret = RandomNumberGenerator.GetBytes(32);
        var keyText = isXml ? Convert.ToBase64String(secret) : Convert.ToHexString(secret);
        File.WriteAllText(
            _folder.File("key"),
            isXml
                ? $"<KeyFile><Meta><Version>1.00</Version></Meta><Key><Data>{keyText}</Data></Key></KeyFile>"
                : keyText
        );
        if (major == 3)
        {
            CreateOld(passwords[0], secret, value);
        }
        else
        {
            Create(cipher, passwords[0], value);
        }

        var found = await SearchedChild.SearchAsync(
            typeof(KeyMemoryTests),
            nameof(Uses_a_database),
            _folder,
            () =>
            {
                var needles = new Dictionary<string, byte[]>();
                Add(needles, "1", passwords[0], secret);
                Add(needles, "2", passwords[0], secret);
                Add(needles, "3", passwords[1], secret);
                Add(needles, "4", passwords[0], secret);
                needles["place in the recovery file"] = Encoding.UTF8.GetBytes(place);
                needles["place in UTF-16"] = Encoding.Unicode.GetBytes(place);
                foreach (var (name, bytes) in KeyForms.Of("key in the key file", secret))
                {
                    needles[name] = bytes;
                }
                needles["text of the key file"] = Encoding.UTF8.GetBytes(keyText);
                needles["text of the key file in UTF-16"] = Encoding.Unicode.GetBytes(keyText);
                needles["value"] = Encoding.UTF8.GetBytes(value);
                needles["value in UTF-16"] = Encoding.Unicode.GetBytes(value);
                needles["value of the other version"] = Encoding.UTF8.GetBytes(merged);
                needles["the same in UTF-16"] = Encoding.Unicode.GetBytes(merged);
                return needles;
            }
        );

        Assert.Empty(found);
    }

    /// <summary>Opens, edits and saves the database, gives it another password and closes it.</summary>
    private static void Use(string folder)
    {
        var typed = File.ReadAllLines(Path.Combine(folder, "typed"));
        var argon2 = new CollectingArgon2();
        var reader = new KdbxReader(argon2, Engine.Ciphers);
        var writer = new KdbxWriter(argon2, Engine.Ciphers);
        using var credentials = Credentials(folder, typed[0]);
        using var file = File.OpenRead(Path.Combine(folder, "1"));
        var opened = (OpenResult.Opened)
            reader.Open(file, credentials, KeyDerivationLimits.Default, CancellationToken.None);
        using var database = (Model.KdbxDatabase)opened.Database;
        using var key = opened.Key;
        Mock.Entry(Mock.Editor(database), database.Root.Group, ("Title", "Another", false));
        Merge();
        Write("2", key);
        Recover();
        using var others = Credentials(folder, typed[1]);
        using var other = (
            (DeriveResult.Derived)writer.DeriveKey(others, key.Cost, CancellationToken.None)
        ).Key;
        Write("3", other);
        using var again = File.OpenRead(Path.Combine(folder, "3"));
        var checkedAgain = (OpenResult.Opened)reader.Open(again, other, CancellationToken.None);
        checkedAgain.Database.Dispose();
        checkedAgain.Key.Dispose();

        // Another version of the file, opened with the same key.
        void Merge()
        {
            using var again = File.OpenRead(Path.Combine(folder, "1"));
            var second = (OpenResult.Opened)reader.Open(again, key, CancellationToken.None);
            second.Key.Dispose();
            using var other = (Model.KdbxDatabase)second.Database;
            using var text = Typed(File.ReadAllText(Path.Combine(folder, "merged")));
            Mock.Editor(other)
                .AddEntry(other.Root.Group, draft =>
                    draft.SetField("Password", text, isProtected: true)
                );
            var result = new KdbxMerger().Plan(database, other, CancellationToken.None);
            using var plan = ((MergePlanResult.Planned)result).Plan;
            Assert.Equal(MergeOutcome.Applied, plan.Apply(() => { }, CancellationToken.None));
        }

        // The recovery file: a copy in memory with the place of the database, written and read back.
        void Recover()
        {
            using var place = Typed(File.ReadAllText(Path.Combine(folder, "place")));
            using var note = new SecretBytes(place.Span.Length);
            Encoding.UTF8.GetBytes(place.Span, note.Span);
            using (var copy = database.Snapshot(note.Span)!)
            {
                using var target = File.Create(Path.Combine(folder, "4"));
                Assert.IsType<WriteResult.Written>(
                    writer.Write(copy, target, key, true, CancellationToken.None)
                );
            }
            using var written = File.OpenRead(Path.Combine(folder, "4"));
            var recovered = (OpenResult.Opened)reader.Open(written, key, CancellationToken.None);
            using var taken = recovered.Database.TakeNote()!;
            Assert.True(taken.Span.SequenceEqual(note.Span));
            recovered.Database.Dispose();
            recovered.Key.Dispose();
        }

        void Write(string name, DerivedKey with)
        {
            using var target = File.Create(Path.Combine(folder, name));
            Assert.IsType<WriteResult.Written>(
                writer.Write(database, target, with, true, CancellationToken.None)
            );
        }
    }

    private static DatabaseCredentials Credentials(string folder, string hidden)
    {
        using var keyFile = File.OpenRead(Path.Combine(folder, "key"));
        using var content = new SecretBytes((int)keyFile.Length);
        // Without the buffer of the stream, which nobody clears.
        RandomAccess.Read(keyFile.SafeFileHandle, content.Span, 0);
#pragma warning disable CA2000 // The credentials dispose their parts.
        return new DatabaseCredentials(Typed(hidden), new SecretBytes(content.Span));
#pragma warning restore CA2000
    }

    /// <summary>A KDBX 3.1 file, which this program only reads: a save makes it KDBX 4.</summary>
    private void CreateOld(string password, byte[] keyFile, string value) =>
        File.WriteAllBytes(
            _folder.File("1"),
            new MockFile
            {
                Major = 3,
                Minor = 1,
                IsCompressed = true,
                Password = password,
                KeyFile = keyFile,
                Document = MockFile.Wrap(
                    MockFile.Entry(
                        "<String><Key>Password</Key>"
                            + $"<Value Protected=\"True\">{{p:{value}}}</Value></String>"
                    ),
                    "<HeaderHash>{hash}</HeaderHash>"
                ),
            }
                .WithFields3()
                .Build()
        );

    private void Create(DatabaseCipher cipher, string password, string value)
    {
        using var database = Assert.IsType<Model.KdbxDatabase>(
            Engine
                .Writer()
                .Create(
                    Mock.Settings with
                    {
                        Header = new DatabaseHeader(4, 0, cipher, true, _cost),
                    }
                )
        );
        Mock.Entry(
            Mock.Editor(database),
            database.Root.Group,
            ("Title", "Mock", false),
            ("Password", value, true)
        );
        using var credentials = Credentials(_folder.Path, Hide(password));
        using var key = Assert
            .IsType<DeriveResult.Derived>(
                Engine.Writer().DeriveKey(credentials, _cost, TestContext.Current.CancellationToken)
            )
            .Key;
        var (result, file) = Saved.Write(database, key);
        Assert.IsType<WriteResult.Written>(result);
        File.WriteAllBytes(_folder.File("1"), file);
    }

    private void Add(
        Dictionary<string, byte[]> needles,
        string name,
        string password,
        byte[] keyFile
    )
    {
        var file = File.ReadAllBytes(_folder.File(name));
        using var credentials = Credentials(_folder.Path, Hide(password));
        var opened = Assert.IsType<OpenResult.Opened>(Fixture.Open(file, credentials));
        using var database = opened.Database;
        using var key = opened.Key;
        var isOld = opened.Database.Header.Major == 3;
        var secrets = isOld
            ? KeyForms.SecretsOfBoth(MockFile.Seed, password, keyFile, key)
            : KeyForms.Secrets(file, password, keyFile, key);
        foreach (var (secret, bytes) in secrets)
        {
            foreach (var (form, changed) in KeyForms.Of($"file {name}: {secret}", bytes))
            {
                needles[form] = changed;
            }
        }
        foreach (
            var (form, changed) in KeyForms.Of(
                $"file {name}: password",
                Encoding.UTF8.GetBytes(password)
            )
        )
        {
            needles[form] = changed;
        }
        needles[$"file {name}: password in UTF-16"] = Encoding.Unicode.GetBytes(password);
    }

    private static string Password() => "mock-" + RandomNumberGenerator.GetHexString(24);

    /// <summary>
    /// The other process reads the password from a file, and the search must not find that copy.
    /// </summary>
    private static string Hide(string password) =>
        string.Concat(password.Select(each => $"{each ^ 0x5A5A:X4}"));

    private static SecretText Typed(string hidden)
    {
        using var text = new SecretCharacters(hidden.Length / 4);
        for (var i = 0; i < text.Array.Length; i++)
        {
            text.Array[i] = (char)(
                ushort.Parse(
                    hidden.AsSpan(4 * i, 4),
                    NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture
                ) ^ 0x5A5A
            );
        }
        return new SecretText(text.Span);
    }

    /// <summary>
    /// Collects during each derivation, which moves every array that is not pinned and leaves the old
    /// bytes.
    /// </summary>
    private sealed class CollectingArgon2 : IArgon2
    {
        public bool Supports(Argon2Cost cost) => Engine.Argon2.Supports(cost);

        public SecretBytes Derive(
            ReadOnlySpan<byte> password,
            ReadOnlySpan<byte> salt,
            Argon2Cost cost,
            int tagLength,
            CancellationToken cancel
        )
        {
            using var started = new ManualResetEventSlim();
            var collections = Task.Run(
                () =>
                {
                    started.Set();
                    for (var i = 0; i < 5; i++)
                    {
                        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
                    }
                },
                CancellationToken.None
            );
            started.Wait(TestSettings.Bound, CancellationToken.None);
            var key = Engine.Argon2.Derive(password, salt, cost, tagLength, cancel);
            Assert.True(collections.Wait(TestSettings.Bound, CancellationToken.None));
            return key;
        }
    }
}
