using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using QKeyhold.Core.IO;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.IO;

/// <summary>
/// Who may read a file of the program and a document of the user, on Linux and macOS. The umask belongs to
/// the whole process, so no other test runs meanwhile.
/// </summary>
[CollectionDefinition(nameof(UnixAccessTests), DisableParallelization = true)]
[Collection(nameof(UnixAccessTests))]
[SuppressMessage(
    "Interoperability",
    "CA1416:Validate platform compatibility",
    Justification = "Every test is skipped on Windows."
)]
public sealed class UnixAccessTests : IDisposable
{
    private const string _owner = "600";

    private readonly TemporaryFolder _folder;
    private readonly uint? _before;

    public UnixAccessTests()
    {
        Assert.SkipWhen(Path.DirectorySeparatorChar == '\\', "Windows uses access lists");
        // After the skip, which throws: nothing is disposed then.
        _folder = new TemporaryFolder();
        _before = SetUmask(0b000_010_010);
    }

    public void Dispose()
    {
        if (_before is { } mask)
        {
            // macOS returns 16 bits; the rest is not defined.
            _ = SetUmask(mask & 0b111_111_111);
        }
        _folder.Dispose();
    }

    [Theory]
    [InlineData("022", "644")]
    [InlineData("077", _owner)]
    [InlineData("002", "664")]
    public void A_new_document_follows_the_umask(string umask, string expected)
    {
        _ = SetUmask(Convert.ToUInt32(umask, 8));
        var path = _folder.File("a.csv");

        Save(path);

        Assert.Equal(expected, Mode(path));
    }

    /// <summary>The bits are there before the content is, so nobody reads it meanwhile.</summary>
    [Theory]
    [InlineData("022", _owner)]
    [InlineData("022", "640")]
    [InlineData("077", "664")]
    [InlineData("022", "444")]
    public void A_replaced_document_keeps_its_bits_from_the_first_byte(string umask, string mode)
    {
        var path = Existing("a.csv", mode);
        _ = SetUmask(Convert.ToUInt32(umask, 8));
        string? during = null;

        Save(path, () => during = Mode(Temporary));

        Assert.Equal(mode, during);
        Assert.Equal(mode, Mode(path));
        Assert.Equal([1], File.ReadAllBytes(path));
    }

    /// <summary>
    /// They would let the content run with the rights of its owner. Linux drops them at the first byte, so the
    /// test looks before.
    /// </summary>
    [Fact]
    public void A_replaced_document_loses_set_user_and_set_group()
    {
        var path = Existing("a.csv", "6755");
        string? during = null;

        Save(path, () => during = Mode(Temporary));

        Assert.Equal("755", during);
        Assert.Equal("755", Mode(path));
    }

    /// <summary>Between the creation and the old bits nobody else can open it.</summary>
    [Fact]
    public void A_document_that_replaces_another_starts_as_the_owners_own()
    {
        var path = Existing("a.csv", "640");
        var os = new RecordingTraits();

        AtomicFile.WriteWithFolderAccess(
            path,
            stream => stream.WriteByte(1),
            os,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(1, os.OwnerOnly);
        Assert.Equal("640", Mode(path));
    }

    /// <summary>It would stay closed to those who could read the old one, beside it.</summary>
    [Fact]
    public void A_document_that_cannot_get_the_old_bits_goes_away()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Uses a file of /proc.");
        var path = Existing("a.csv", "640");

        Assert.Throws<UnauthorizedAccessException>(() =>
            new RefusingTraits().CreateWithFolderAccess(_folder.File("new"), path)
        );

        Assert.Equal([path], Directory.GetFiles(_folder.Path));
    }

    /// <summary>On Linux the bits of a link itself let everybody write.</summary>
    [Fact]
    public void A_document_in_the_place_of_a_link_is_a_new_one()
    {
        var victim = Existing("victim", "640");
        var path = _folder.File("a.csv");
        File.CreateSymbolicLink(path, victim);

        Save(path);

        Assert.Equal("644", Mode(path));
        Assert.Null(new FileInfo(path).LinkTarget);
        Assert.Empty(File.ReadAllBytes(victim));
        Assert.Equal("640", Mode(victim));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_file_of_the_program_is_for_its_owner_only(bool replaces)
    {
        _ = SetUmask(0);
        var path = replaces ? Existing("a.conf", "666") : _folder.File("a.conf");

        AtomicFile.Write(path, "text", OsTraits.Current);

        Assert.Equal(_owner, Mode(path));
    }

    private string Temporary => Directory.GetFiles(_folder.Path, "*.tmp").Single();

    private static void Save(string path, Action? before = null) =>
        AtomicFile.WriteWithFolderAccess(
            path,
            stream =>
            {
                before?.Invoke();
                stream.WriteByte(1);
            },
            OsTraits.Current,
            TestContext.Current.CancellationToken
        );

    private string Existing(string name, string mode)
    {
        var path = _folder.File(name);
        File.WriteAllText(path, "");
        File.SetUnixFileMode(path, (UnixFileMode)Convert.ToInt32(mode, 8));
        return path;
    }

    private static string Mode(string path) => Convert.ToString((int)File.GetUnixFileMode(path), 8);

    [DllImport("libc", EntryPoint = "umask")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern uint SetUmask(uint mask);

    /// <summary>Counts what is created for the owner only.</summary>
    private sealed class RecordingTraits : UnixTraits
    {
        internal int OwnerOnly { get; private set; }

        private protected override UnixFile Files { get; } =
            OperatingSystem.IsMacOS() ? new MacFile() : new LinuxFile();

        public override string UserSettings(Func<string, string?> environment, string home) => home;

        public override FileStream OpenOwnerOnly(string path, FileStreamOptions options)
        {
            OwnerOnly++;
            return base.OpenOwnerOnly(path, options);
        }
    }

    /// <summary>Its new files refuse other bits, as those of /proc do.</summary>
    private sealed class RefusingTraits : UnixTraits
    {
        public override string UserSettings(Func<string, string?> environment, string home) => home;

        public override FileStream OpenOwnerOnly(string path, FileStreamOptions options)
        {
            base.OpenOwnerOnly(path, options).Dispose();
            return new FileStream("/proc/self/comm", FileMode.Open, FileAccess.Write);
        }
    }
}
