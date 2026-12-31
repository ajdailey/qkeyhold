using System.Security.Cryptography;
using System.Text;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Crypto;
using QKeyhold.Kdbx.Merging;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// Counts the arrays and strings with a secret in them after each way a key takes. The garbage collector
/// is held back, so a copy that lived for a moment is found too, which a search of a program that goes on
/// can miss. Copies on a stack and in native memory do not count here: <see cref="KeyMemoryTests"/>
/// finds those.
/// </summary>
public sealed class KeyCopyTests
{
    private static readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>
    /// In a process of its own, because only one test at a time can hold the garbage collector back and
    /// the others allocate too much.
    /// </summary>
    [Theory]
    [InlineData(nameof(Count_a_password))]
    [InlineData(nameof(Count_key_files))]
    [InlineData(nameof(Count_derivations))]
    [InlineData(nameof(Count_writing_and_reading_with_AES))]
    [InlineData(nameof(Count_writing_and_reading_with_ChaCha20))]
    [InlineData(nameof(Count_a_merge))]
    [InlineData(nameof(Count_a_planted_copy))]
    public async Task No_copy_is_left_behind(string way)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux shows a program its own memory.");
        var (code, text) = await ChildTest.RunAsync(typeof(KeyCopyTests), way);
        Assert.True(code == 0, text);
        Assert.Contains("Failed: 0", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Total: 0", text, StringComparison.Ordinal);
    }

    [Fact(Explicit = true)]
    public void Count_a_password()
    {
        var password = RandomNumberGenerator.GetHexString(32);
        using var credentials = Fixture.Credentials(password);
        using var twice = Fixture.Credentials(password);
        CompositeKey.Create(twice, Cancel).Dispose();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(password));
        using var copies = new ManagedCopies(
            Encoding.Unicode.GetBytes(password),
            Encoding.UTF8.GetBytes(password),
            hash,
            SHA256.HashData(hash)
        );

        CompositeKey.Create(credentials, Cancel).Dispose();

        Assert.Equal([0, 0, 0, 0], copies.CountNew());
    }

    [Fact(Explicit = true)]
    public void Count_key_files()
    {
        var hexadecimal = Convert.ToHexString(_key);
        var base64 = Convert.ToBase64String(_key);
        byte[][] files =
        [
            _key,
            Encoding.UTF8.GetBytes(hexadecimal),
            Encoding.UTF8.GetBytes(
                $"<KeyFile><Meta><Version>1.00</Version></Meta><Key><Data>{base64}</Data></Key></KeyFile>"
            ),
            Encoding.UTF8.GetBytes(
                $"<KeyFile><Meta><Version>2.0</Version></Meta><Key><Data>{hexadecimal}</Data></Key></KeyFile>"
            ),
        ];
        using var copies = new ManagedCopies(
            _key,
            Encoding.UTF8.GetBytes(hexadecimal),
            Encoding.Unicode.GetBytes(hexadecimal)
        );
        var counts = new List<int[]>();
        foreach (var file in files)
        {
            using (var content = new SecretBytes(file))
            {
                KeyFile.ReadKey(content, Cancel).Dispose();
            }
            counts.Add(copies.CountNew());
        }

        Assert.All(counts, each => Assert.Equal([0, 0, 0], each));
    }

    [Fact(Explicit = true)]
    public void Count_derivations()
    {
        // Small ones: much pinned memory starts a collection in spite of the region.
        var costs = new[]
        {
            new KeyDerivationCost(KeyDerivationFunction.AesKdf, 1000, 0, 1),
            new KeyDerivationCost(KeyDerivationFunction.Argon2d, 2, 1 << 16, 2),
            new KeyDerivationCost(KeyDerivationFunction.Argon2id, 2, 1 << 16, 1),
        };
        var salt = new byte[32];
        var runner = new KeyDerivationRunner(Engine.Argon2);
        var found = new List<int[]>();
        using var input = new SecretBytes(_key);
        var derived = costs.Select(cost => Derive(cost)).ToArray();
        using var copies = new ManagedCopies([_key, .. derived]);
        foreach (var cost in costs)
        {
            runner.Run(input, cost, salt, Cancel).Dispose();
            found.Add(copies.CountNew());
        }

        Assert.All(found, counts => Assert.Equal([0, 0, 0, 0], counts));

        byte[] Derive(KeyDerivationCost cost)
        {
            using var key = runner.Run(input, cost, salt, Cancel);
            return key.Key.Span.ToArray();
        }
    }

    [Fact(Explicit = true)]
    public void Count_writing_and_reading_with_AES() =>
        CountWritingAndReading(DatabaseCipher.Aes256);

    [Fact(Explicit = true)]
    public void Count_writing_and_reading_with_ChaCha20() =>
        CountWritingAndReading(DatabaseCipher.ChaCha20);

    /// <summary>The cipher of the content, with and without compression, and the inner cipher.</summary>
    private static void CountWritingAndReading(DatabaseCipher cipher)
    {
        foreach (var isCompressed in (bool[])[true, false])
        {
            using var database = Mock.New();
            database.MarkSaved(
                database.Header with
                {
                    Cipher = cipher,
                    IsCompressed = isCompressed,
                }
            );
            var value = RandomNumberGenerator.GetHexString(32);
            Mock.Entry(Mock.Editor(database), database.Root.Group, ("Password", value, true));
            using var key = Saved.Key(
                new KeyDerivationCost(KeyDerivationFunction.Argon2id, 1, 1 << 16, 1)
            );
            var (_, file) = Saved.Write(database, key);
            var secrets = KeyForms.Secrets(file, Fixture.Password, [], key);
            using var copies = new ManagedCopies([
                .. secrets.Values,
                Encoding.UTF8.GetBytes(value),
                Encoding.Unicode.GetBytes(value),
            ]);

            // The key and the protected value of the file.
            using (var opened = Fixture.Opened(Open(file, key)))
            {
                Saved.Write(opened, key);
                // The recovery file.
                using var copy = (Model.KdbxDatabase)opened.Snapshot("mock"u8)!;
                Saved.Write(copy, key);
            }

            Assert.All(copies.CountNew().Zip([.. secrets.Keys, "value", "value"]), each =>
                Assert.True(each.First == 0, $"{cipher}, {isCompressed}: {each}")
            );
        }
    }

    /// <summary>
    /// Plan and change, with values that win, that lose, that only one version has, and that are compared
    /// because their times are the same.
    /// </summary>
    [Fact(Explicit = true)]
    public void Count_a_merge()
    {
        string[] values =
        [
            .. Enumerable.Range(0, 4).Select(_ => RandomNumberGenerator.GetHexString(32)),
        ];
        using var start = Mock.New();
        var clock = new MockClock();
        var entry = Mock.Entry(
            Mock.Editor(start, clock),
            start.Root.Group,
            ("Password", values[0], true)
        );
        using var open = Saved.Reopened(start);
        using var other = Saved.Reopened(start);
        clock.Now = clock.Now.AddHours(1);
        Mock.Set(
            Mock.Editor(open, clock),
            open.Root.Group.EntryList[0],
            "Password",
            values[1],
            true
        );
        Mock.Set(
            Mock.Editor(other, clock),
            other.Root.Group.EntryList[0],
            "Password",
            values[2],
            true
        );
        Mock.Entry(Mock.Editor(other, clock), other.Root.Group, ("Password", values[3], true));
        Assert.Equal(entry.Id, open.Root.Group.EntryList[0].Id);
        using var copies = new ManagedCopies([
            .. values.Select(Encoding.UTF8.GetBytes),
            .. values.Select(Encoding.Unicode.GetBytes),
        ]);

        using (
            var plan = ((MergePlanResult.Planned)new KdbxMerger().Plan(open, other, Cancel)).Plan
        )
        {
            Assert.Equal(MergeOutcome.Applied, plan.Apply(() => { }, Cancel));
        }
        Assert.Equal(2, open.Root.Group.EntryList.Count);
        open.Dispose();
        other.Dispose();

        Assert.Equal(new int[8], copies.CountNew());
    }

    /// <summary>The count sees an array that nothing refers to any more.</summary>
    [Fact(Explicit = true)]
    public void Count_a_planted_copy()
    {
        using var secret = new SecretBytes(_key);
        using var copies = new ManagedCopies(_key);
        Assert.Equal([0], copies.CountNew());

        Assert.Equal(_key.Length, Plant(secret));

        Assert.Equal([1], copies.CountNew());
        Assert.Equal([0], copies.CountNew());
    }

    private static int Plant(SecretBytes secret) => secret.Span.ToArray().Length;

    private static OpenResult Open(byte[] file, DerivedKey key) =>
        Engine.Reader().Open(new MemoryStream(file), key, Cancel);
}
