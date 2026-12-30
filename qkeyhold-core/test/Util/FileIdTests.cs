using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Util;

/// <summary>What tells one file from another, and a place here from one on another computer.</summary>
public sealed class FileIdTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void A_file_keeps_its_number_under_another_name_and_through_a_link()
    {
        var (first, second) = (Make("first"), Make("second"));
        var id = OsTraits.Current.FileId(first);

        Assert.False(string.IsNullOrEmpty(id));
        Assert.NotEqual(id, OsTraits.Current.FileId(second));
        File.AppendAllText(first, "more");
        Assert.Equal(id, OsTraits.Current.FileId(first));
        File.Move(first, _folder.File("third"));
        Assert.Equal(id, OsTraits.Current.FileId(_folder.File("third")));
        File.Move(second, _folder.File("third"), overwrite: true);
        Assert.NotEqual(id, OsTraits.Current.FileId(_folder.File("third")));
        Links.ToFile(_folder.File("link"), _folder.File("third"));
        Assert.Equal(
            OsTraits.Current.FileId(_folder.File("third")),
            OsTraits.Current.FileId(_folder.File("link"))
        );
    }

    [Fact]
    public void Without_a_file_there_is_no_number()
    {
        Assert.Null(OsTraits.Current.FileId(_folder.File("none")));
        Assert.Null(OsTraits.Current.FileId(_folder.File("none", "none")));
    }

    [Fact]
    public void The_temporary_folder_is_on_this_computer()
    {
        Assert.False(OsTraits.Current.IsOnNetwork(_folder.Path));
        Assert.False(OsTraits.Current.IsOnNetwork(_folder.File("none", "none")));
    }

    /// <summary>The name decides, so nobody is contacted: the names are of no computer.</summary>
    [Theory]
    [InlineData(@"\\mock-host.invalid\share\a.kdbx")]
    [InlineData(@"\\?\UNC\mock-host.invalid\share\a.kdbx")]
    [InlineData(@"\\mock-host.invalid@SSL\share\a.kdbx")]
    public void A_share_of_Windows_is_on_the_network(string path)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Paths of Windows.");

        Assert.True(OsTraits.Current.IsOnNetwork(path));
    }

    /// <summary>A path without a letter, as in the note of a recovery file that somebody made.</summary>
    [Fact]
    public void A_root_that_Windows_does_not_know_counts_as_the_network()
    {
        // On Linux and macOS this path has no root at all, which .NET refuses in the same way.
        Assert.True(new WindowsTraits().IsOnNetwork(@"\??\UNC\mock-host.invalid\share\a.kdbx"));
    }

    /// <summary>The first use of such a folder mounts a share.</summary>
    [Fact]
    public void A_folder_that_mounts_a_share_is_on_the_network()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Reads the mounts of Linux.");
        var place = File.ReadLines("/proc/self/mounts")
            .Select(line => line.Split(' '))
            .FirstOrDefault(parts => parts is [_, not "/proc/sys/fs/binfmt_misc", "autofs", ..]);
        Assert.SkipWhen(place is null, "No such folder here.");

        Assert.True(OsTraits.Current.IsOnNetwork(Path.Combine(place![1], "none", "a.kdbx")));
    }

    private string Make(string name)
    {
        File.WriteAllText(_folder.File(name), name);
        return _folder.File(name);
    }
}
