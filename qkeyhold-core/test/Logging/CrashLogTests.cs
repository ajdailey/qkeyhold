using QKeyhold.Core.Logging;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Logging;

public sealed class CrashLogTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Unsafe_characters_in_the_error_are_cleaned()
    {
        var error = new IOException("one\u001b[2J\u202e", new IOException("two"));

        var lines = Write(error);

        Assert.Equal("QKeyhold 1", lines[0]);
        Assert.Contains("one_[2J_", lines[1], StringComparison.Ordinal);
        Assert.True(lines.Length > 2);
        Assert.DoesNotContain(string.Concat(lines), char.IsControl);
    }

    [Fact]
    public void A_long_error_is_cut() =>
        Assert.Equal(
            CrashLog.LongestError,
            Write(new string('x', CrashLog.LongestError + 1))[1].Length
        );

    [Fact]
    public void An_old_file_that_cannot_be_deleted_does_not_hide_the_new_one()
    {
        Directory.CreateDirectory(_folder.File("logs"));
        var os = new HeldFiles();
        for (var i = 0; i < CrashLog.Kept; i++)
        {
            File.WriteAllText(_folder.File("logs", $"crash-20200101T00000000{i}Z-1.log"), "");
        }

        var path = CrashLog.Write(_folder.File("logs"), os, "QKeyhold 1", "error");

        Assert.True(File.Exists(path));
        Assert.Equal(1, os.Refused);
    }

    private string[] Write(object error)
    {
        var path = CrashLog.Write(_folder.File("logs"), OsTraits.Current, "QKeyhold 1", error);
        Assert.NotNull(path);
        return File.ReadAllLines(path);
    }

    /// <summary>A system on which another program holds every file.</summary>
    private sealed class HeldFiles : OsTraits
    {
        internal int Refused { get; private set; }

        public override FileShare SingleWriter => Current.SingleWriter;

        public override string UserSettings(Func<string, string?> environment, string home) => home;

        public override bool IsFileName(string name) => Current.IsFileName(name);

        public override void MoveFile(string source, string target, TimeSpan patience) =>
            Current.MoveFile(source, target, patience);

        public override void DeleteFile(string path, TimeSpan patience)
        {
            Refused++;
            throw new IOException("mock held file");
        }

        public override void CreateOwnerOnlyFolder(string path) =>
            Current.CreateOwnerOnlyFolder(path);

        public override FileStream OpenOwnerOnly(string path, FileStreamOptions options) =>
            Current.OpenOwnerOnly(path, options);
    }
}
