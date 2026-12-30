using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.Core.Config;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Storage;

/// <summary>The folder of the recovery files when its drive goes, or when something else has its name.</summary>
public sealed class RecoveryPlaceTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly RecoveryFolder _recovery;

    /// <summary>Not portable unless a test says so.</summary>
    public RecoveryPlaceTests() => _recovery = In(SettingsMode.User);

    /// <summary>A portable program on a stick, whose mount point stays when it is pulled out.</summary>
    private string Mount => _folder.File("mount");

    private string Program => Path.Combine(Mount, "app");

    private string Root => Path.Combine(Program, "recovery");

    private string Marker => Path.Combine(Program, SettingsLocation.PortableMarker);

    public void Dispose() => _folder.Dispose();

    /// <summary>What went to the computer would be hidden once the stick is back.</summary>
    [Theory]
    [InlineData("nothing", true)]
    [InlineData("the mount point", true)]
    [InlineData("a folder with the name", true)]
    [InlineData("the recovery folder", true)]
    [InlineData("nothing", false)]
    [InlineData("the mount point", false)]
    [InlineData("a folder with the name", false)]
    public void Nothing_goes_to_the_computer_without_the_stick(string left, bool hasFolder)
    {
        var recovery = Portable();
        Assert.True(recovery.FindOrphans().IsReadable);
        if (hasFolder)
        {
            recovery.Claim().Dispose();
        }
        Directory.Move(Mount, _folder.File("pulled"));
        if (left != "nothing")
        {
            Directory.CreateDirectory(
                left switch
                {
                    "the mount point" => Mount,
                    "a folder with the name" => Program,
                    _ => Root,
                }
            );
        }
        var before = Everything();

        Assert.Throws<DirectoryNotFoundException>(recovery.Claim);

        Assert.Equal(before, Everything());
        Assert.Equal(left == "the recovery folder", recovery.FindOrphans().IsReadable);

        string[] Everything() =>
            Directory.Exists(Mount)
                ? Directory.GetFileSystemEntries(Mount, "*", SearchOption.AllDirectories)
                : [];
    }

    /// <summary>A stick gets another number each time, and no edit may have made the folder yet.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_folder_above_that_is_another_one_is_used(bool isPortable)
    {
        var recovery = isPortable ? Portable() : _recovery;
        Directory.CreateDirectory(Program);
        Assert.True(recovery.FindOrphans().IsReadable);
        // The old one stays, or the drive could give its number again.
        Directory.Move(Mount, _folder.File("pulled"));
        Directory.CreateDirectory(Program);
        if (isPortable)
        {
            Assert.Throws<DirectoryNotFoundException>(recovery.Claim);
            File.WriteAllText(Marker, "");
        }

        recovery.Claim().Dispose();

        Assert.True(recovery.FindOrphans().IsReadable);
        Assert.True(Directory.Exists(Root));
    }

    /// <summary>A settings folder that somebody deleted is made again.</summary>
    [Fact]
    public void Outside_of_portable_mode_a_missing_folder_above_is_made()
    {
        _recovery.Claim().Dispose();
        Directory.Delete(Mount, recursive: true);
        Assert.True(_recovery.FindOrphans().IsReadable);

        _recovery.Claim().Dispose();

        Assert.True(Directory.Exists(Root));
    }

    /// <summary>Before the first edit nothing is there, not even the settings folder.</summary>
    [Fact]
    public void A_folder_that_is_only_missing_is_no_failure()
    {
        Assert.True(_recovery.FindOrphans().IsReadable);

        _recovery.Claim().Dispose();
        Directory.Delete(Root, recursive: true);

        Assert.True(_recovery.FindOrphans().IsReadable);
    }

    [Theory]
    [InlineData("file")]
    [InlineData("link to nothing")]
    [InlineData("no access")]
    public void A_folder_that_cannot_be_asked_is_told(string what)
    {
        Directory.CreateDirectory(Program);
        switch (what)
        {
            case "file":
                File.WriteAllText(Root, "mock");
                break;
            case "link to nothing":
                Links.ToFolder(Root, _folder.File("none"));
                break;
            default:
                Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions.");
                UnixMode.Set(Program, UnixFileMode.None);
                break;
        }

        var orphans = _recovery.FindOrphans();

        if (what == "no access" && !OperatingSystem.IsWindows())
        {
            UnixMode.Set(
                Program,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            );
        }
        Assert.False(orphans.IsReadable);
        Assert.Empty(orphans.Files);
    }

    /// <summary>A user can have moved the folder and left a link.</summary>
    [Fact]
    public void A_link_to_a_folder_is_one()
    {
        Directory.CreateDirectory(Program);
        Directory.CreateDirectory(_folder.File("elsewhere"));
        Links.ToFolder(Root, _folder.File("elsewhere"));

        Assert.True(_recovery.FindOrphans().IsReadable);
        _recovery.Claim().Dispose();
    }

    private RecoveryFolder Portable()
    {
        Directory.CreateDirectory(Program);
        File.WriteAllText(Marker, "");
        return In(SettingsMode.Portable);
    }

    private RecoveryFolder In(SettingsMode mode) =>
        new(
            RecoverySettings.Default(new SettingsLocation(Program, mode)),
            OsTraits.Current,
            NullLogger.Instance
        );
}
