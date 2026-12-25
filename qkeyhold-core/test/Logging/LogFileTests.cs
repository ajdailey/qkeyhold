using QKeyhold.Core.Logging;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Logging;

public sealed class LogFileTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Lines_are_appended_across_openings()
    {
        var file = Create();
        var path = file.Open();
        file.Write("one");
        file.Close();
        file.Write("lost");
        file.Open();
        file.Write("two");
        file.Close();

        Assert.Equal(["one", "two"], File.ReadAllLines(path));
    }

    /// <summary>An open for writing waits for a reader otherwise.</summary>
    [Fact]
    public async Task A_pipe_with_the_name_of_the_log_holds_nothing_up()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no such files.");
        var pipe = _folder.File("qkeyhold.log");
        await SpecialFile.MakeAsync(SpecialKind.Pipe, pipe);
        var file = Create();

        var path = await Task.Run(file.Open, TestContext.Current.CancellationToken).Bounded();

        file.Close();
        Assert.NotEqual(pipe, path);
    }

    [Fact]
    public void A_full_file_moves_aside()
    {
        var file = Create(maxBytes: 10);
        var path = file.Open();
        file.Write("12345678");
        file.Write("next");
        file.Close();

        Assert.Equal(["12345678"], File.ReadAllLines(path + ".1"));
        Assert.Equal(["next"], File.ReadAllLines(path));
    }

    [Fact]
    public void A_second_writer_gets_a_file_of_its_own()
    {
        var first = Create();
        var second = Create();

        Assert.EndsWith("qkeyhold.log", first.Open(), StringComparison.Ordinal);
        Assert.EndsWith(
            $"qkeyhold-{Environment.ProcessId}.log",
            second.Open(),
            StringComparison.Ordinal
        );

        first.Close();
        second.Close();
    }

    [Fact]
    public void Opening_deletes_only_old_files_of_other_processes()
    {
        var old = _folder.File("qkeyhold-1.log");
        var recent = _folder.File("qkeyhold-2.log");
        var other = _folder.File("notes.log");
        foreach (var path in new[] { old, recent, other })
        {
            File.WriteAllText(path, "");
        }
        var past = DateTime.UtcNow - LogFile.MaxAge - TimeSpan.FromHours(1);
        File.SetLastWriteTimeUtc(old, past);
        File.SetLastWriteTimeUtc(other, past);

        var file = Create();
        file.Open();
        file.Close();

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));
        Assert.True(File.Exists(other));
    }

    [Fact]
    public void A_link_under_the_name_of_a_second_log_file_is_not_followed_out()
    {
        var logs = Directory.CreateDirectory(_folder.File("logs")).FullName;
        var victim = _folder.File("victim");
        File.WriteAllText(victim, "old");
        Links.ToFile(Path.Combine(logs, $"qkeyhold-{Environment.ProcessId}.log"), victim);
        var first = new LogFile(logs, OsTraits.Current);
        first.Open();
        try
        {
            Assert.Throws<IOException>(() => new LogFile(logs, OsTraits.Current).Open());
        }
        finally
        {
            first.Close();
        }

        Assert.Equal("old", File.ReadAllText(victim));
    }

    [Fact]
    public void A_crash_file_holds_the_error_and_the_oldest_go()
    {
        for (var i = 0; i < CrashLog.Kept; i++)
        {
            File.WriteAllText(_folder.File($"crash-20200101T00000000{i}Z-1.log"), "");
        }

        var path = CrashLog.Write(
            _folder.Path,
            OsTraits.Current,
            "heading",
            new InvalidOperationException("cause")
        );

        Assert.Contains("cause", File.ReadAllText(path!), StringComparison.Ordinal);
        Assert.Equal(CrashLog.Kept, Directory.GetFiles(_folder.Path, "crash-*").Length);
        Assert.False(File.Exists(_folder.File("crash-20200101T000000000Z-1.log")));
    }

    private LogFile Create(long maxBytes = LogFile.DefaultMaxBytes) =>
        new(_folder.Path, OsTraits.Current, maxBytes);
}
