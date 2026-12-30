using QKeyhold.Core.IO;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.IO;

public sealed class ConfiguredPathTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public ConfiguredPathTests()
    {
        File.WriteAllText(_folder.File("file"), "");
        Directory.CreateDirectory(_folder.File("folder"));
    }

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void A_relative_path_starts_from_the_given_folder()
    {
        Assert.Equal(_folder.File("file"), Resolve("file", PathKind.File));
        Assert.Equal(_folder.File("file"), Resolve("folder/../file", PathKind.File));
    }

    [Fact]
    public void A_full_path_stays_and_loses_its_last_separator()
    {
        var path = _folder.File("folder") + Path.DirectorySeparatorChar;

        Assert.Equal(_folder.File("folder"), Resolve(path, PathKind.Folder));
    }

    [Theory]
    [InlineData("file", PathKind.Folder)]
    [InlineData("file", PathKind.FolderOrMissing)]
    [InlineData("folder", PathKind.File)]
    [InlineData("folder", PathKind.FileOrMissing)]
    [InlineData("", PathKind.FileOrMissing)]
    [InlineData("  ", PathKind.FileOrMissing)]
    [InlineData("a\0b", PathKind.FileOrMissing)]
    public void The_wrong_kind_or_no_path_is_refused(string value, PathKind kind) =>
        Assert.ThrowsAny<IOException>(() => Resolve(value, kind));

    [Fact]
    public void A_missing_one_is_fine_only_where_it_may_be_missing()
    {
        var missing = _folder.File("missing");

        Assert.Equal(missing, Resolve("missing", PathKind.FileOrMissing));
        Assert.Equal(missing, Resolve("missing", PathKind.FolderOrMissing));
        var failure = Assert.Throws<FileNotFoundException>(() => Resolve("missing", PathKind.File));
        // The path is private, and a log prints the whole exception.
        Assert.DoesNotContain(missing, failure.ToString(), StringComparison.Ordinal);
        Assert.Throws<DirectoryNotFoundException>(() => Resolve("missing", PathKind.Folder));
    }

    [Theory]
    [InlineData("notes.txt:stream")]
    [InlineData("folder/NUL")]
    [InlineData("com1.log")]
    public void Windows_devices_and_streams_are_refused(string value) =>
        Assert.Throws<IOException>(() =>
            ConfiguredPath.Resolve(value, _folder.Path, PathKind.FileOrMissing, new WindowsTraits())
        );

    [Theory]
    [InlineData(@"\\.\PhysicalDrive0")]
    [InlineData(@"\\.\pipe\agent")]
    [InlineData(@"\\?\C:\file")]
    [InlineData(@"\??\C:\file")]
    [InlineData(@"\??\UNC\mock-host.invalid\share\file")]
    [InlineData("//./COM1")]
    public void On_Windows_device_paths_are_refused(string value)
    {
        Assert.SkipUnless(Path.DirectorySeparatorChar == '\\', "Only Windows has such paths");

        Assert.Throws<IOException>(() => Resolve(value, PathKind.FileOrMissing));
    }

    private string Resolve(string value, PathKind kind) =>
        ConfiguredPath.Resolve(value, _folder.Path, kind, OsTraits.Current);
}
