using System.Security.Cryptography;
using System.Text;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Crypto;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>The key of a key file, whatever its form.</summary>
public sealed class KeyFileTests
{
    private const string Digits =
        "000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f";

    private static readonly byte[] _key = Convert.FromHexString(Digits);

    /// <summary>The start of the SHA-256 of the key.</summary>
    private static readonly string _check = Convert.ToHexString(SHA256.HashData(_key))[..8];

    /// <summary>Each form was tried with KeePass 2.62; <c>docs/format.md</c> has the results.</summary>
    [Fact]
    public void A_key_file_gives_its_key()
    {
        var base64 = Convert.ToBase64String(_key);
        Assert.All(
            (string[])
                [
                    Digits,
                    Digits.ToUpperInvariant(),
                    Xml("1.00", $"<Data>{base64}</Data>"),
                    Xml("1.0", $"<Data>\n {base64[..9]} {base64[9..]}\t</Data>"),
                    Xml("2.0", $"<Data Hash=\"{_check}\">\n{Digits[..32]}\n {Digits[32..]}</Data>"),
                    Xml("2.1", $"<Data Hash=\"{_check.ToLowerInvariant()}\">{Digits}</Data>"),
                    Xml("2.0", $"<Data>{Digits}</Data>"),
                    "\ufeff" + Xml("2.0", $"<Data Hash=\"{_check}\">{Digits}</Data>"),
                    "\n" + Xml("1.00", $"<Data>{base64}</Data>")[22..],
                ],
            file => Assert.Equal(_key, Key(Encoding.UTF8.GetBytes(file)))
        );
        Assert.Equal(_key, Key(_key));
        Assert.Equal([1, 2], Key(Encoding.UTF8.GetBytes(Xml("1.00", "<Data>AQI=</Data>"))));
    }

    /// <summary>
    /// The text of a key goes through a buffer for characters. The parser stops in the middle of it when
    /// the file is not well-formed or the user cancels.
    /// </summary>
    [Theory]
    [InlineData("</Data>", false)]
    [InlineData("<Inner/></Data>", false)]
    [InlineData("&mock;</Data>", false)]
    [InlineData("</Data>", true)]
    public void The_characters_of_a_key_are_cleared(string end, bool cancels)
    {
        // The parser asks for more than one part of the file.
        var data = $"<Data>{new string('A', cancels ? 20_000 : 64)}{end}";
        using var file = new SecretBytes(Encoding.UTF8.GetBytes(Xml("1.00", data)));
        using var cancel = new CancellationTokenSource();
        var made = new List<char[]>();
        SecretCharacters.Made.Value = array =>
        {
            made.Add(array);
            if (cancels)
            {
                cancel.Cancel();
            }
        };

        var failure = Record.Exception(() => KeyFile.ReadKey(file, cancel.Token).Dispose());

        Assert.Equal(cancels, failure is OperationCanceledException);
        // A broken file is read twice.
        Assert.NotEmpty(made);
        Assert.All(made, each => Assert.False(each.AsSpan().ContainsAnyExcept('\0')));
    }

    [Fact]
    public void Any_other_file_gives_its_hash() =>
        Assert.All(
            (string[])
                [
                    "",
                    "x",
                    Digits + "\n",
                    Digits[1..],
                    "\ufeff" + Digits,
                    "x" + Digits[1..],
                    "<Other/>",
                    "<KeyFile>",
                    Xml("2.0", $"<Data>{Digits}</Data>") + "<",
                    "<!DOCTYPE KeyFile>" + Xml("2.0", $"<Data>{Digits}</Data>")[22..],
                ],
            file =>
            {
                var bytes = Encoding.UTF8.GetBytes(file);
                Assert.Equal(SHA256.HashData(bytes), Key(bytes));
            }
        );

    /// <summary>The parser reads them itself.</summary>
    [Fact]
    public void A_key_file_in_another_encoding_has_the_same_key()
    {
        var text = Xml("2.0", $"<Data>{Digits}</Data>");
        var key = Key(Encoding.UTF8.GetBytes(text));
        Assert.All(
            (Encoding[])
                [
                    new UTF8Encoding(true),
                    Encoding.Latin1,
                    new UnicodeEncoding(false, true),
                    new UnicodeEncoding(true, true),
                ],
            encoding =>
            {
                var name = encoding is UnicodeEncoding ? "utf-16" : encoding.WebName;
                var file =
                    $"<?xml version=\"1.0\" encoding=\"{name}\"?><!-- \u00e9 -->"
                    + text[text.IndexOf("<KeyFile", StringComparison.Ordinal)..];
                Assert.Equal(key, Key([.. encoding.GetPreamble(), .. encoding.GetBytes(file)]));
            }
        );
        byte[] broken = [.. "<?xml version=\"1.0\" encoding=\"utf-16\"?>"u8, 0xFF];
        Assert.Equal(SHA256.HashData(broken), Key(broken));
    }

    [Fact]
    public void A_key_file_without_a_usable_key_is_refused() =>
        Assert.All(
            (string[])
                [
                    "<KeyFile/>",
                    Xml("1.00", ""),
                    Xml("1.00", "<Data/>"),
                    Xml("1.00", "<Data>***</Data>"),
                    Xml("1.00", "<Data><b/></Data>"),
                    Xml("2.0", $"<Data Hash=\"00000000\">{Digits}</Data>"),
                    Xml("2.0", $"<Data Hash=\"\">{Digits}</Data>"),
                    Xml("2.0", $"<Data Hash=\"{_check}\">{Digits[1..]}</Data>"),
                    Xml("2.0", "<Data>xx</Data>"),
                    Xml("3.0", $"<Data>{Digits}</Data>"),
                    Xml("", $"<Data>{Digits}</Data>"),
                ],
            file =>
            {
                using var credentials = new DatabaseCredentials(
                    null,
                    new SecretBytes(Encoding.UTF8.GetBytes(file))
                );
                Assert.Equal(
                    new OpenResult.Refused(DatabaseError.DamagedKeyFile),
                    Fixture.Open(MockFile.Version4().Build(), credentials)
                );
            }
        );

    /// <summary>
    /// The hash of the file in place of an error would be another key. The parser took 350 MiB for
    /// 3 MB of attributes.
    /// </summary>
    [Fact]
    public void An_xml_key_file_beyond_the_limit_is_refused()
    {
        var attributes = string.Concat(Enumerable.Range(0, 20_000).Select(i => $" a{i}=\"\""));
        var blanks = new string(' ', KeyFile.MostXmlBytes);
        foreach (
            var file in (string[])
                [
                    Xml("2.0", $"<Data>{Digits}</Data>") + blanks,
                    $"<KeyFile{attributes}/>",
                    $"<Other{attributes}/>",
                    "<KeyFile>" + string.Concat(Enumerable.Repeat("<a>", 30_000)),
                    $"<!--{blanks}--><Other/>",
                ]
        )
        {
            using var content = new SecretBytes(Encoding.UTF8.GetBytes(file));
            var before = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(
                DatabaseError.KeyFileTooLarge,
                Assert.Throws<KdbxException>(() => ReadKey(content)).Error
            );
            Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 20 << 20);
        }
        // What stands behind the root element of another file is never parsed.
        var other = Encoding.UTF8.GetBytes($"<Other>{blanks}{blanks}</Other>");
        Assert.Equal(SHA256.HashData(other), Key(other));
        var full = Xml("2.0", $"<Data>{Digits}</Data>");
        Assert.Equal(_key, Key(Encoding.UTF8.GetBytes(full + blanks[full.Length..])));
    }

    [Fact]
    public void A_cancel_ends_the_reading_of_a_key_file()
    {
        using var file = new SecretBytes(
            Encoding.UTF8.GetBytes(Xml("2.0", $"<Data>{Digits}</Data>"))
        );
        Assert.Throws<OperationCanceledException>(() =>
            KeyFile.ReadKey(file, new CancellationToken(true))
        );
    }

    private static string Xml(string version, string key) =>
        "<?xml version=\"1.0\"?>\n<KeyFile><Meta><Version>"
        + $"{version}</Version></Meta><Key>{key}</Key></KeyFile>";

    private static byte[] Key(byte[] file)
    {
        using var content = new SecretBytes(file);
        using var key = ReadKey(content);
        return key.Span.ToArray();
    }

    private static SecretBytes ReadKey(SecretBytes content) =>
        KeyFile.ReadKey(content, TestContext.Current.CancellationToken);
}
