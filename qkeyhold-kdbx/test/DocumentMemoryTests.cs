using System.Security.Cryptography;
using System.Text;
using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// Searches the memory of another process for the document of databases it has opened. In KDBX 3.1 the key of
/// the protected values stands unencrypted in the file, so their encrypted form gives them away too.
/// </summary>
public sealed class DocumentMemoryTests : IDisposable
{
    private const int Entries = 300;

    /// <summary>Several files, because other work of the runtime can write over what is left.</summary>
    private const int Files = 3;

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData(3, nameof(Closed), true)]
    [InlineData(3, nameof(Canceled), true)]
    [InlineData(3, nameof(Broken), true)]
    [InlineData(3, nameof(Damaged), false)]
    [InlineData(4, nameof(Closed), true)]
    [InlineData(4, nameof(Canceled), true)]
    [InlineData(4, nameof(Broken), true)]
    [InlineData(4, nameof(Damaged), false)]
    public async Task No_protected_value_stays(int major, string way, bool isCompressed)
    {
        Assert.SkipUnless(
            OperatingSystem.IsLinux(),
            "Only Linux shows a program the memory of its child."
        );
        string[] texts = [.. Enumerable.Range(0, Files * Entries).Select(_ => Text())];
        List<string> encrypted = [];
        for (var i = 0; i < Files; i++)
        {
            var (file, document) = Build(
                major,
                way,
                isCompressed,
                texts[(i * Entries)..((i + 1) * Entries)]
            );
            File.WriteAllBytes(_folder.File($"{i}.kdbx"), file);
            encrypted.AddRange(document);
        }

        var found = await SearchedChild.SearchAsync(typeof(DocumentMemoryTests), way, _folder, () =>
        {
            var needles = new Dictionary<string, byte[]>();
            foreach (var text in texts.Concat(encrypted))
            {
                needles[text] = Encoding.UTF8.GetBytes(text);
                needles[text + " in UTF-16"] = Encoding.Unicode.GetBytes(text);
            }
            return needles;
        });

        Assert.Empty(found);
    }

    [Fact(Explicit = true)]
    public Task Closed() => OpenAsync(0, null);

    [Fact(Explicit = true)]
    public Task Canceled() => OpenAsync(Entries / 2, null);

    [Fact(Explicit = true)]
    public Task Broken() => OpenAsync(0, DatabaseError.InvalidContent);

    [Fact(Explicit = true)]
    public Task Damaged() => OpenAsync(0, DatabaseError.DamagedContent);

    /// <summary>Opens each file.</summary>
    /// <param name="canceledAt">The protected value that cancels, or 0.</param>
    /// <param name="error">Why no file opens, or null.</param>
    private static Task OpenAsync(int canceledAt, DatabaseError? error) =>
        SearchedChild.RunAsync(() =>
        {
            for (var i = 0; i < Files; i++)
            {
                using var file = File.OpenRead(Path.Combine(SearchedChild.Folder, $"{i}.kdbx"));
                using var cancel = new CancellationTokenSource();
                using var credentials = Fixture.Credentials(Fixture.Password);
                var reader = new KdbxReader(
                    Engine.Argon2,
                    new CancelingCiphers(cancel, canceledAt),
                    new KdbxLimits { Clock = new ManualClock() }
                );
                OpenResult Open() =>
                    reader.Open(file, credentials, KeyDerivationLimits.Default, cancel.Token);
                if (canceledAt > 0)
                {
                    Assert.ThrowsAny<OperationCanceledException>(Open);
                }
                else if (error is null)
                {
                    using var database = Fixture.Opened(Open());
                    Assert.Equal(Entries, database.Root.Group.Entries.Count);
                }
                else
                {
                    Assert.Equal(error, Assert.IsType<OpenResult.Refused>(Open()).Error);
                }
            }
        });

    /// <summary>A file, and its protected values as they are in the document.</summary>
    private static (byte[] File, string[] Encrypted) Build(
        int major,
        string way,
        bool isCompressed,
        string[] texts
    )
    {
        // Every tenth value is an attachment in KDBX 3.1, which alone has them in the document.
        var isAttachment = (int i) => major == 3 && i % 10 == 9;
        string[] entries =
        [
            .. texts.Select(
                (text, i) =>
                    MockFile.Entry(
                        "<String><Key>Title</Key><Value>Mock</Value></String>"
                            + (
                                isAttachment(i)
                                    ? ""
                                    : $"<String><Key>Password</Key><Value Protected=\"True\">{{p:{text}}}</Value></String>"
                            )
                    )
            ),
        ];
        var attachments = string.Concat(
            texts
                .Index()
                .Where(each => isAttachment(each.Index))
                .Select(each =>
                    $"<Binary ID=\"{each.Index}\" Compressed=\"True\" Protected=\"True\">{{z:{each.Item}}}</Binary>"
                )
        );
        string[] encrypted = [];
        var file = new MockFile
        {
            Major = major,
            Minor = major == 3 ? 1 : 0,
            IsCompressed = isCompressed,
            BlockSize = 10_000,
            Document = MockFile.Wrap(
                string.Concat(entries.Take(Entries * 3 / 4))
                    + (way == nameof(Broken) ? "<Notes></Note>" : "")
                    + string.Concat(entries.Skip(Entries * 3 / 4)),
                major == 3
                    ? $"<HeaderHash>{{hash}}</HeaderHash><Binaries>{attachments}</Binaries>"
                    : ""
            ),
            ChangeContent = content =>
            {
                encrypted = Encrypted(content, isCompressed);
                return content;
            },
            ChangeBlocks = blocks =>
            {
                if (way == nameof(Damaged))
                {
                    blocks[^3][^1] ^= 1;
                }
            },
        };
        file = major == 3 ? file.WithFields3() : file.WithFields4();
        return (file.Build(), encrypted);
    }

    private static string[] Encrypted(byte[] content, bool isCompressed)
    {
        if (isCompressed)
        {
            using var target = new MemoryStream();
            using (
                var gzip = new System.IO.Compression.GZipStream(
                    new MemoryStream(content),
                    System.IO.Compression.CompressionMode.Decompress
                )
            )
            {
                gzip.CopyTo(target);
            }
            content = target.ToArray();
        }
        return
        [
            .. Encoding
                .UTF8.GetString(content)
                .Split("Protected=\"True\">")
                .Skip(1)
                .Select(each => each.Split('<')[0]),
        ];
    }

    private static string Text() => "mock " + RandomNumberGenerator.GetHexString(19);
}
