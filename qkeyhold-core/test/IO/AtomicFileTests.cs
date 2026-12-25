using QKeyhold.Core.IO;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.IO;

public sealed class AtomicFileTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void The_text_replaces_the_file_and_no_temporary_file_stays()
    {
        var path = _folder.File("new", "a.conf");

        AtomicFile.Write(path, "one", OsTraits.Current);
        AtomicFile.Write(path, "two", OsTraits.Current);

        Assert.Equal("two", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(_folder.File("new")));
    }

    [Fact]
    public void A_link_under_a_guessed_temporary_name_is_not_followed()
    {
        Assert.SkipWhen(Path.DirectorySeparatorChar == '\\', "Links need a privilege on Windows");
        var victim = _folder.File("victim");
        File.WriteAllText(victim, "old");
        var path = _folder.File("a.conf");
        File.CreateSymbolicLink($"{path}.{Environment.ProcessId}.tmp", victim);

        AtomicFile.Write(path, "new", OsTraits.Current);

        Assert.Equal("old", File.ReadAllText(victim));
        Assert.Null(new FileInfo(path).LinkTarget);
    }

    [Fact]
    public void A_failed_replacement_leaves_no_temporary_file()
    {
        var path = _folder.File("occupied");
        Directory.CreateDirectory(path);

        Assert.ThrowsAny<Exception>(() => AtomicFile.Write(path, "new", OsTraits.Current));

        Assert.Empty(Directory.GetFiles(_folder.Path));
    }

    [Fact]
    public async Task On_Windows_a_held_file_is_replaced_once_released()
    {
        Assert.SkipUnless(Path.DirectorySeparatorChar == '\\', "Only Windows refuses the move");
        var from = _folder.File("from");
        var to = _folder.File("to");
        File.WriteAllText(from, "new");
        File.WriteAllText(to, "old");
        var held = new FileStream(to, FileMode.Open, FileAccess.Read, FileShare.Read);
        Task move;
        try
        {
            Assert.ThrowsAny<Exception>(() => OsTraits.Current.MoveFile(from, to, TimeSpan.Zero));
            move = Task.Run(
                () => OsTraits.Current.MoveFile(from, to, TestSettings.Bound),
                TestContext.Current.CancellationToken
            );
        }
        finally
        {
            held.Dispose();
        }

        await move;
        Assert.Equal("new", File.ReadAllText(to));
    }

    [Fact]
    public void On_Unix_folder_and_file_belong_to_the_owner_only()
    {
        Assert.SkipWhen(Path.DirectorySeparatorChar == '\\', "Windows uses access lists");
        var path = _folder.File("new", "a.conf");

        AtomicFile.Write(path, "one", OsTraits.Current);

#pragma warning disable CA1416 // Skipped on Windows above.
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
            File.GetUnixFileMode(_folder.File("new"))
        );
#pragma warning restore CA1416
    }
}
