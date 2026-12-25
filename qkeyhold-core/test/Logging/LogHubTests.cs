using Microsoft.Extensions.Logging;
using QKeyhold.Core.Logging;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Logging;

public sealed class LogHubTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly StringWriter _error = new();
    private readonly RecentLog _recent = new();
    private readonly LogFile _file;
    private readonly LogHub _hub;
    private readonly ILogger _log;

    public LogHubTests()
    {
        _file = new LogFile(_folder.File("logs"), OsTraits.Current);
        _hub = new LogHub(_error, LogLevel.Warning, _recent, _file);
        _log = _hub.CreateLogger("QKeyhold.Core.Sample");
    }

    public void Dispose()
    {
        _hub.Dispose();
        _error.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public void Each_destination_takes_its_own_levels()
    {
        var path = _file.Open();
        _log.LogDebug("fine");
        _log.LogInformation("normal");
        _log.LogWarning("bad");
        _file.Close();

        Assert.Equal(1, Lines(_error.ToString()));
        Assert.Equal(2, _recent.Snapshot().Count);
        Assert.Equal(3, Lines(File.ReadAllText(path)));
    }

    [Fact]
    public void Debug_is_off_until_the_file_is_open()
    {
        Assert.False(_log.IsEnabled(LogLevel.Debug));
        _file.Open();
        Assert.True(_log.IsEnabled(LogLevel.Debug));
    }

    [Fact]
    public void A_line_holds_time_level_thread_category_and_message()
    {
        var line = LogHub.Format(
            new DateTime(2026, 12, 23, 9, 5, 7, 45),
            LogLevel.Warning,
            12,
            "Sample",
            "one\r\ntwo\u001b[31m",
            null
        );

        Assert.Equal("2026-12-23 09:05:07,045 WARN  [12] Sample - one__two_[31m", line);
    }

    [Fact]
    public void Direction_and_format_characters_are_replaced_too() =>
        Assert.EndsWith(
            " - a_b_c_",
            Format("a\u202eb\u200bc\u2028", null),
            StringComparison.Ordinal
        );

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    [InlineData("\u0085")]
    [InlineData("\u2028")]
    public void No_line_of_an_exception_looks_like_a_record(string end)
    {
        var forged = Format("forged", null);

        var record = Format(
            "real",
            new IOException("one" + end + forged, new IOException("\u202etwo" + end + forged))
        );

        var lines = record.Split(["\r\n", "\n", "\r", "\u0085", "\u2028"], StringSplitOptions.None);
        Assert.True(lines.Length > 1);
        Assert.All(lines.Skip(1), line =>
            Assert.StartsWith("    ", line, StringComparison.Ordinal)
        );
        Assert.DoesNotContain('\u202e', record);
    }

    /// <summary>A file can choose the text of a failure, and each record stays in memory.</summary>
    [Fact]
    public void A_long_message_and_exception_are_cut()
    {
        var line = new string('x', LogHub.LongestLine);
        var rest = new string('\n', LogHub.LongestException);

        var parts = Format(line + "y", new IOException(line + "yy\n" + rest))
            .Split(Environment.NewLine);

        Assert.EndsWith(" - " + line + "...", parts[0], StringComparison.Ordinal);
        Assert.EndsWith("x...", parts[1], StringComparison.Ordinal);
        Assert.InRange(string.Concat(parts).Length, 0, 5 * LogHub.LongestException);
        Assert.Equal("    ...", parts[^1]);
    }

    private static string Format(string message, Exception? exception) =>
        LogHub.Format(
            new DateTime(2026, 12, 23, 9, 5, 7, 45),
            LogLevel.Warning,
            12,
            "Sample",
            message,
            exception
        );

    private static int Lines(string text) => text.Count(c => c == '\n');
}
