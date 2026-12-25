using QKeyhold.Core.IO;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.IO;

public sealed class SafePathTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData("notes.txt")]
    [InlineData("caf\u00e9 \u6f22")]
    [InlineData("missing")]
    public void A_plain_name_gives_the_path_under_the_folder(string name) =>
        Assert.Equal(_folder.File(name), Child(name));

    [Theory]
    [InlineData("..")]
    [InlineData("../other")]
    [InlineData("in/../../other")]
    [InlineData("/etc/passwd")]
    [InlineData("a\0b")]
    [InlineData("")]
    public void Another_name_is_refused_and_not_repeated(string name)
    {
        var refusal = Assert.Throws<IOException>(() => Child(name));

        Assert.Equal("The name is not the name of one file or folder.", refusal.Message);
    }

    [Theory]
    [InlineData(@"..\other")]
    [InlineData(@"C:\other")]
    [InlineData("notes.txt:stream")]
    [InlineData("NUL")]
    [InlineData("notes.")]
    public void On_Windows_its_own_forms_are_refused_too(string name) =>
        Assert.Throws<IOException>(() => SafePath.Child(_folder.Path, name, new WindowsTraits()));

    [Fact]
    public void A_folder_that_is_not_a_full_path_is_refused() =>
        Assert.Throws<ArgumentException>(() => SafePath.Child("in", "a", OsTraits.Current));

    [Fact]
    public void A_link_to_a_place_outside_is_refused()
    {
        var folder = Create("in");
        Create("out");
        Link("in/absolute", _folder.File("out"));
        Link("in/relative", Path.Join("..", "out"));
        Link("in/missing", _folder.File("out", "missing"));
        Link("in/sibling", _folder.File("in2"));
        Link("in/self", ".");

        foreach (var name in (string[])["absolute", "relative", "missing", "sibling", "self"])
        {
            Assert.Throws<IOException>(() => SafePath.Child(folder, name, OsTraits.Current));
        }
    }

    [Fact]
    public void A_link_that_leads_out_through_another_link_is_refused()
    {
        var folder = Create("in");
        Create("out");
        Link("in/first", _folder.File("out"));
        Link("in/second", Path.Join("first", "file"));

        Assert.Throws<IOException>(() => SafePath.Child(folder, "second", OsTraits.Current));
    }

    [Fact]
    public void A_link_inside_the_folder_and_a_folder_behind_a_link_are_fine()
    {
        Create("real");
        File.WriteAllText(_folder.File("real", "target"), "");
        Link("real/link", "target");
        Link("alias", _folder.File("real"));
        var folder = _folder.File("alias");

        Assert.Equal(Path.Join(folder, "link"), SafePath.Child(folder, "link", OsTraits.Current));
    }

    [Fact]
    public void Links_that_go_around_are_refused()
    {
        Link("one", "two");
        Link("two", "one");

        Assert.Throws<IOException>(() => Child("one"));
    }

    private string Child(string name) => SafePath.Child(_folder.Path, name, OsTraits.Current);

    private string Create(string name) => Directory.CreateDirectory(_folder.File(name)).FullName;

    private void Link(string path, string target)
    {
        try
        {
            Directory.CreateSymbolicLink(_folder.File(path.Split('/')), target);
        }
        catch (IOException e) when (Path.DirectorySeparatorChar == '\\')
        {
            Assert.Skip("This Windows account may not create links: " + e.Message);
        }
    }
}
