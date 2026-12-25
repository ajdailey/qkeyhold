using QKeyhold.Core.IO;
using QKeyhold.Core.Logging;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.IO;

/// <summary>.NET reports a file at the size limit of the account by an exception that is no IOException.</summary>
public sealed class SizeLimitTests : IDisposable
{
    private const string FolderVariable = "QKEYHOLD_TEST_LIMIT_FOLDER";

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>Runs only when named, by the test below, with a limit of 1 MiB for each file.</summary>
    [Fact(Explicit = true)]
    public void Writes_past_the_limit()
    {
        OsTraits.Current.SurviveSizeLimit();
        var folder = Environment.GetEnvironmentVariable(FolderVariable)!;
        var large = new string('x', 2 << 20);

        Assert.Throws<IOException>(() =>
            AtomicFile.Write(Path.Combine(folder, "settings"), large, OsTraits.Current)
        );
        Assert.Null(CrashLog.Write(folder, OsTraits.Current, large, "mock"));
        var log = new LogFile(folder, OsTraits.Current);
        log.Open();
        log.Write(large);
        Assert.False(log.IsOpen);
        File.WriteAllText(Path.Combine(folder, "done"), "");
    }

    [Fact]
    public async Task A_file_at_the_limit_of_the_account_is_a_failed_write()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no such limit.");

        var (code, text) = await ChildTest.RunAsync(
            typeof(SizeLimitTests),
            nameof(Writes_past_the_limit),
            1024,
            [(FolderVariable, _folder.Path)]
        );

        Assert.True(code == 0, $"{code} {text}");
        Assert.True(File.Exists(_folder.File("done")));
        Assert.Empty(Directory.GetFiles(_folder.Path, "*.tmp"));
    }
}
