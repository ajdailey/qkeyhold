using System.Text;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Crypto;
using QKeyhold.Kdbx;

namespace QKeyhold.Tool.Tests;

public sealed class ToolTests : IDisposable
{
    private const string Password = "mock-password";

    private static readonly string _data = Path.Combine(AppContext.BaseDirectory, "data");

    private static readonly KdbxReader _reader = new(new Argon2(), new StreamCiphers());
    private static readonly KdbxWriter _writer = new(new Argon2(), new StreamCiphers());

    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();
    private readonly MockPasswords _passwords = new();

    public void Dispose()
    {
        _output.Dispose();
        _error.Dispose();
    }

    [Fact]
    public void Info_shows_the_header_and_asks_for_nothing()
    {
        Assert.Equal(0, Run("info", "keepass-41-aes-argon2id-both.kdbx"));

        Assert.Equal(
            """
            Format:         KDBX 4.1
            Cipher:         Aes256
            Compressed:     yes
            Key derivation: Argon2id, 2 passes, 256 KiB, 2 lanes

            """,
            Lines(_output)
        );
        Assert.Equal([], _passwords.Calls);
    }

    [Theory]
    [InlineData("password", "asked")]
    [InlineData("keyfile", "", "--no-password", "--key-file", "key-xml2.keyx")]
    [InlineData("both", "read 7", "--password-fd", "7", "--key-file", "key-xml2.keyx")]
    public void Check_counts_and_shows_no_entry_data(
        string credentials,
        string call,
        params string[] options
    )
    {
        Assert.Equal(0, Run(["check", $"keepass-41-aes-argon2id-{credentials}.kdbx", .. options]));

        Assert.Equal(call, string.Join(' ', _passwords.Calls));
        Assert.EndsWith(
            """
            Groups:         6
            Entries:        4
            History:        2
            Attachments:    3
            Read only:      no

            """,
            Lines(_output),
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("mock", _output.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("", _error.ToString());
    }

    [Fact]
    public void A_failure_is_named_without_the_path()
    {
        _passwords.Value = "other";
        Assert.Equal(1, Run("check", "keepass-41-aes-argon2id-password.kdbx"));
        Assert.Equal(1, Run("check", "keepass-31-aes-aeskdf-password.kdbx"));
        Assert.Equal(1, Run("info", "key-xml2.keyx"));
        Assert.Equal(1, Run("info", "mock-missing"));

        Assert.Equal(
            """
            Not read: WrongKey
            Not read: WrongKeyOrDamaged
            Not read: NotADatabase
            Cannot read or write a file: FileNotFoundException

            """,
            Lines(_error)
        );
    }

    [Fact]
    public void A_cost_over_the_limit_is_shown_and_can_be_accepted()
    {
        var reader = new CostlyReader();
        var tool = new Tool(reader, _writer, _passwords, _output, _error);
        string[] arguments = ["check", "key-xml2.keyx"];

        Assert.Equal(1, tool.Run(arguments, _data, TestContext.Current.CancellationToken));
        Assert.Equal(
            "Over the limit: Argon2d, 3 passes, 4194304 KiB, 5 lanes. Use --any-cost to go on.",
            _error.ToString().Trim()
        );
        Assert.Equal(
            1,
            tool.Run([.. arguments, "--any-cost"], _data, TestContext.Current.CancellationToken)
        );
        Assert.Equal([false, true], reader.Allowed);
    }

    [Fact]
    public void Rewrite_writes_a_new_file_and_no_other()
    {
        using var folder = new TemporaryFolder();
        var target = folder.File("mock.kdbx");

        Assert.Equal(0, Run("rewrite", "keepass-41-aes-argon2id-password.kdbx", target));

        Assert.Equal(
            """
            Format:         KDBX 4.1
            Cipher:         Aes256
            Compressed:     yes
            Key derivation: Argon2id, 2 passes, 256 KiB, 2 lanes
            Needs KDBX 4.1: GroupTags, QualityCheck, IconDetails, CustomDataTimes

            """,
            Lines(_output)
        );
        Assert.Equal(0, Run("check", target));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(target)
            );
        }

        var written = File.ReadAllBytes(target);
        Assert.Equal(1, Run("rewrite", "keepass-41-aes-argon2id-password.kdbx", target));
        Assert.Equal(1, Run("rewrite", target, target));
        Assert.Equal(written, File.ReadAllBytes(target));
        const string Refusal = "The target cannot be created, or it exists already.\n";
        Assert.Equal(Refusal + Refusal, Lines(_error));
    }

    [Fact]
    public void Rewrite_converts_an_old_version_only_when_told()
    {
        using var folder = new TemporaryFolder();
        var target = folder.File("mock.kdbx");
        string[] arguments = ["rewrite", "keepass-31-aes-aeskdf-password.kdbx", target];

        Assert.Equal(1, Run(arguments));
        Assert.Equal("Not written: OldVersion\n", Lines(_error));
        Assert.Empty(Directory.GetFileSystemEntries(folder.Path));

        Assert.Equal(0, Run([.. arguments, "--convert"]));
        Assert.StartsWith("Format:         KDBX 4.0\n", Lines(_output), StringComparison.Ordinal);
    }

    /// <summary>A part of a database must not stay under the name of a whole one.</summary>
    [Theory]
    [InlineData("full", "Cannot read or write a file: IOException")]
    [InlineData("limit", "The target is larger than the system allows.")]
    [InlineData("cancel", "Canceled.")]
    public void A_write_that_fails_leaves_no_file(string failure, string message)
    {
        using var folder = new TemporaryFolder();
        using var cancel = new CancellationTokenSource();
        Tool? tool = null;
        var writer = new MockWriter(
            (target, token) =>
            {
                Assert.True(tool!.IsWriting);
                target.Write([1, 2, 3]);
                Assert.Equal(3, target.Length);
                cancel.Cancel();
                throw failure switch
                {
                    "full" => new IOException("Full."),
                    // As FileStream does at a limit of the size of files.
                    "limit" => new ArgumentOutOfRangeException(nameof(target)),
                    _ => new OperationCanceledException(token),
                };
            }
        );
        tool = new Tool(_reader, writer, _passwords, _output, _error);

        Assert.Equal(1, tool.Run(Rewrite(folder.File("a")), _data, cancel.Token));

        Assert.False(tool.IsWriting);
        Assert.Equal(message + "\n", Lines(_error));
        Assert.Empty(Directory.GetFileSystemEntries(folder.Path));
    }

    /// <summary>
    /// Someone who may change the folder puts another file under the name. Windows does not let them
    /// while the target is open.
    /// </summary>
    [Fact]
    public void A_file_of_someone_else_is_not_deleted()
    {
        using var folder = new TemporaryFolder();
        var path = folder.File("a");
        var writer = new MockWriter(
            (target, _) =>
            {
                target.Write([1, 2, 3]);
                target.Flush();
                File.Move(path, folder.File("moved"));
                File.WriteAllText(path, "other");
                throw new IOException("Full.");
            }
        );
        var tool = new Tool(_reader, writer, _passwords, _output, _error);

        Assert.Equal(1, tool.Run(Rewrite(path), _data, TestContext.Current.CancellationToken));

        if (OperatingSystem.IsWindows())
        {
            Assert.Empty(Directory.GetFileSystemEntries(folder.Path));
        }
        else
        {
            Assert.Equal("other", File.ReadAllText(path));
            Assert.Equal(0, new FileInfo(folder.File("moved")).Length);
        }
    }

    private static string[] Rewrite(string target) =>
        ["rewrite", "keepass-41-aes-argon2id-password.kdbx", target];

    /// <summary>What was typed can be a password in the wrong place, so it is not shown.</summary>
    [Theory]
    [InlineData]
    [InlineData("info")]
    [InlineData("open", "mock-file")]
    [InlineData("check", "--no-password")]
    [InlineData("check", "mock-file", "mock-secret")]
    [InlineData("check", "mock-file", "--password", "mock-secret")]
    [InlineData("check", "mock-file", "--password-fd")]
    [InlineData("check", "mock-file", "--password-fd", "mock-secret")]
    [InlineData("check", "mock-file", "--password-fd", "-1")]
    [InlineData("check", "mock-file", "--password-fd", "0", "--no-password")]
    [InlineData("check", "mock-file", "--key-file")]
    [InlineData("check", "mock-file", "--key-file", "a", "--key-file", "b")]
    [InlineData("info", "mock-file", "--any-cost")]
    [InlineData("check", "mock-file", "--convert")]
    [InlineData("rewrite", "mock-file")]
    [InlineData("rewrite", "mock-file", "--convert")]
    [InlineData("rewrite", "mock-file", "mock-target", "mock-secret")]
    public void A_wrong_command_line_shows_the_usage(params string[] arguments)
    {
        Assert.Equal(2, Run(arguments));
        Assert.Equal(ToolArguments.Usage + "\n", Lines(_error));
        Assert.Equal("", _output.ToString());
    }

    [Fact]
    public void Help_is_no_error()
    {
        Assert.Equal(0, Run("--help"));
        Assert.Equal(ToolArguments.Usage + "\n", Lines(_output));
    }

    /// <summary>Every line ends as the writer's do: CR LF on Windows, LF elsewhere.</summary>
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Lines_end_as_the_system_ends_them(string lineEnd)
    {
        _output.NewLine = _error.NewLine = lineEnd;
        Run("--help");
        Run("check");
        Run("check", "keepass-41-aes-argon2id-password.kdbx");

        Assert.All((StringWriter[])[_output, _error], writer =>
        {
            var text = writer.ToString();
            Assert.EndsWith(lineEnd, text, StringComparison.Ordinal);
            Assert.Equal(text.ReplaceLineEndings(lineEnd), text);
        });
    }

    /// <summary>The file has a key of its own here, so only the command line is at fault.</summary>
    [Fact]
    public void No_password_needs_a_key_file() =>
        Assert.Equal(2, Run("check", "keepass-41-aes-argon2id-password.kdbx", "--no-password"));

    [Theory]
    [InlineData("mock\nrest", "mock")]
    [InlineData("mock\r\n", "mock")]
    [InlineData("mock", "mock")]
    [InlineData("", "")]
    [InlineData(" m\u00e4\U0001F600 \n", " m\u00e4\U0001F600 ")]
    public void The_first_line_of_a_descriptor_is_the_password(string content, string expected)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
        using var password = ConsolePassword.ReadLine(stream);
        Assert.Equal(expected, password.Span);
    }

    [Fact]
    public void A_password_is_never_changed_to_fit()
    {
        using var longest = new MemoryStream(new byte[ConsolePassword.Longest]);
        using var password = ConsolePassword.ReadLine(longest);
        Assert.Equal(ConsolePassword.Longest, password.Span.Length);
        using var tooLong = new MemoryStream(new byte[ConsolePassword.Longest + 1]);
        Assert.Throws<ToolException>(() => ConsolePassword.ReadLine(tooLong));
        using var invalid = new MemoryStream([0x61, 0xFF]);
        var made = new List<char[]>();
        SecretCharacters.Made.Value = made.Add;
        Assert.Throws<ToolException>(() => ConsolePassword.ReadLine(invalid));
        Assert.False(Assert.Single(made).AsSpan().ContainsAnyExcept('\0'));
        var keys = new Queue<ConsoleKeyInfo>(
            Enumerable
                .Repeat(Key('a'), ConsolePassword.Longest + 2)
                .Append(Key('\r', ConsoleKey.Enter))
        );
        Assert.Throws<ToolException>(() => ConsolePassword.ReadKeys(keys.Dequeue));
        Assert.Empty(keys);
    }

    /// <summary>The path of the database and that of the key file.</summary>
    [Theory]
    [InlineData(SpecialKind.Pipe, false)]
    [InlineData(SpecialKind.Pipe, true)]
    [InlineData(SpecialKind.Socket, false)]
    [InlineData(SpecialKind.Device, false)]
    [InlineData(SpecialKind.Device, true)]
    public async Task A_pipe_a_socket_and_a_device_are_refused_at_once(
        SpecialKind kind,
        bool isKeyFile
    )
    {
        using var folder = new TemporaryFolder();
        var path = folder.File("special");
        await SpecialFile.MakeAsync(kind, path);
        var database = folder.File("mock.kdbx");
        File.WriteAllText(database, "");
        string[] arguments = isKeyFile ? ["check", database, "--key-file", path] : ["info", path];
        try
        {
            Assert.Equal(
                1,
                await Task.Run(() => Run(arguments), TestContext.Current.CancellationToken)
                    .Bounded()
            );
        }
        finally
        {
            SpecialFile.Release(kind, path);
        }
        Assert.Contains(
            "a pipe, a socket or a device",
            _error.ToString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Backspace_takes_a_whole_character_back()
    {
        var keys = new Queue<ConsoleKeyInfo>([
            Key('\b', ConsoleKey.Backspace),
            Key('a'),
            Key('\ud83d'),
            Key('\ude00'),
            Key('\b', ConsoleKey.Backspace),
            Key('\0', ConsoleKey.LeftArrow),
            Key('b'),
            Key('c'),
            Key('\b', ConsoleKey.Backspace),
            Key('\r', ConsoleKey.Enter),
        ]);

        using var password = ConsolePassword.ReadKeys(keys.Dequeue);

        Assert.Equal("ab", password.Span);
    }

    /// <summary>
    /// Without it the password would be another one. The keys behind it are taken too, or the shell
    /// would get them.
    /// </summary>
    [Theory]
    [InlineData('\t', ConsoleKey.Tab)]
    [InlineData('\u001b', ConsoleKey.Escape)]
    [InlineData('\u0001', ConsoleKey.A)]
    [InlineData('\u0085', ConsoleKey.None)]
    public void A_control_character_is_refused(char character, ConsoleKey key)
    {
        var keys = new Queue<ConsoleKeyInfo>([
            Key('a'),
            Key(character, key),
            Key('b'),
            Key('\r', ConsoleKey.Enter),
        ]);

        Assert.Throws<ToolException>(() => ConsolePassword.ReadKeys(keys.Dequeue));
        Assert.Empty(keys);
    }

    /// <summary>The output with LF, which the texts of these tests have on every system.</summary>
    private static string Lines(StringWriter writer) => writer.ToString().ReplaceLineEndings("\n");

    private static ConsoleKeyInfo Key(char character, ConsoleKey key = ConsoleKey.None) =>
        new(character, key, false, false, false);

    private int Run(params string[] arguments) =>
        new Tool(_reader, _writer, _passwords, _output, _error).Run(
            arguments,
            _data,
            TestContext.Current.CancellationToken
        );

    private sealed class MockPasswords : IPasswordSource
    {
        internal List<string> Calls { get; } = [];

        internal string Value { get; set; } = Password;

        public SecretText Ask() => Give("asked");

        public SecretText Read(int descriptor) => Give($"read {descriptor}");

        private SecretText Give(string call)
        {
            Calls.Add(call);
            return new SecretText(Value);
        }
    }

    /// <summary>Fails as the test says.</summary>
    private sealed class MockWriter(Action<Stream, CancellationToken> write) : IDatabaseWriter
    {
        public IOpenDatabase Create(NewDatabase settings) => throw new NotSupportedException();

        public DeriveResult DeriveKey(
            DatabaseCredentials credentials,
            KeyDerivationCost cost,
            CancellationToken cancel
        ) => throw new NotSupportedException();

        public WriteResult Write(
            IOpenDatabase database,
            Stream target,
            DerivedKey key,
            bool convertsOldVersion,
            CancellationToken cancel
        )
        {
            write(target, cancel);
            throw new InvalidOperationException("No failure.");
        }
    }

    private sealed class CostlyReader : IDatabaseReader
    {
        private static readonly KeyDerivationCost _cost = new(
            KeyDerivationFunction.Argon2d,
            3,
            1UL << 32,
            5
        );

        internal List<bool> Allowed { get; } = [];

        public InspectResult Inspect(Stream file, CancellationToken cancel) =>
            throw new NotSupportedException();

        public OpenResult Open(
            Stream file,
            DatabaseCredentials credentials,
            KeyDerivationLimits limits,
            CancellationToken cancel
        )
        {
            Allowed.Add(limits.Allow(_cost));
            return new OpenResult.OverLimit(_cost, limits);
        }

        public bool IsDatabase(ReadOnlySpan<byte> file) => throw new NotSupportedException();

        public OpenResult Open(Stream file, DerivedKey key, CancellationToken cancel) =>
            throw new NotSupportedException();

        public DatabaseError? Check(
            DatabaseCredentials credentials,
            DerivedKey key,
            CancellationToken cancel
        ) => throw new NotSupportedException();
    }
}
