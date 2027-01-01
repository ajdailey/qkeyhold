using QKeyhold.Core.Logging;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Logging;

public sealed class UnhandledErrorsTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private string? _end;

    public void Dispose() => _folder.Dispose();

    /// <summary>The runtime would print the message, so the program ends before that.</summary>
    [Fact]
    public void Neither_the_file_nor_the_console_has_the_message()
    {
        var logs = _folder.File("logs");

        Errors(logs).Handle(new IOException("mock-title", new FormatException("mock-user")));

        var file = File.ReadAllText(Assert.Single(Directory.GetFiles(logs)));
        Assert.StartsWith("QKeyhold 1", file, StringComparison.Ordinal);
        Assert.All([file, _end!], each =>
        {
            Assert.Contains("System.IO.IOException", each, StringComparison.Ordinal);
            Assert.Contains("System.FormatException", each, StringComparison.Ordinal);
            Assert.DoesNotContain("mock-", each, StringComparison.Ordinal);
        });
    }

    /// <summary>A program that ends on an error of a thread. On Windows by the real end.</summary>
    [Fact]
    public async Task A_program_ends_with_the_file_and_without_the_message()
    {
        var logs = _folder.File("logs");
        var start = ChildTest.Program(typeof(CrashProgram), nameof(CrashProgram.Crashes));
        start.WorkingDirectory = _folder.Path;
        start.Environment[CrashProgram.Folder] = logs;

        var (code, output, errors) = await ChildProcess.RunAsync(
            start,
            TestContext.Current.CancellationToken
        );

        Assert.True(
            code == (OperatingSystem.IsWindows() ? WindowsEnd.Code : CrashProgram.Code),
            $"{code}: {output}{errors}"
        );
        // The runtime, which reports to the system, starts its text with other words.
        Assert.StartsWith("System.InvalidOperationException", errors, StringComparison.Ordinal);
        var file = await File.ReadAllTextAsync(
            Assert.Single(Directory.GetFiles(logs)),
            TestContext.Current.CancellationToken
        );
        Assert.StartsWith("QKeyhold 1", file, StringComparison.Ordinal);
        Assert.Contains("System.IO.IOException", file, StringComparison.Ordinal);
        Assert.DoesNotContain("flagword", file + output + errors, StringComparison.Ordinal);
    }

    /// <summary>A failure of the start, before the settings are read.</summary>
    [Fact]
    public void Without_a_folder_only_the_console_has_it()
    {
        Errors(null).Handle(new IOException("mock-title"));

        Assert.StartsWith("System.IO.IOException", _end, StringComparison.Ordinal);
        Assert.DoesNotContain("mock-title", _end, StringComparison.Ordinal);
    }

    /// <summary>An exception of a library can fail while it describes itself.</summary>
    [Fact]
    public void An_error_that_fails_to_describe_itself_is_written_too()
    {
        var logs = _folder.File("logs");

        Errors(logs).Handle(new AggregateException(new MuteException()));

        var file = File.ReadAllText(Assert.Single(Directory.GetFiles(logs)));
        Assert.Contains(nameof(MuteException), file, StringComparison.Ordinal);
        Assert.Contains(nameof(MuteException), _end, StringComparison.Ordinal);
    }

    /// <summary>An error that leaves the handler would be reported by the system.</summary>
    [Fact]
    public void A_folder_that_fails_in_any_way_does_not_keep_the_program_from_ending()
    {
        Errors("mock\0folder").Handle(new IOException("mock-title"));

        Assert.StartsWith("System.IO.IOException", _end, StringComparison.Ordinal);
    }

    /// <summary>What the program does, which gives no end of its own.</summary>
    [Fact]
    public void Without_an_end_the_system_s_class_ends_the_program()
    {
        var os = new EndingTraits();

        new UnhandledErrors("QKeyhold 1", os).Handle(new IOException("mock-title"));

        Assert.StartsWith("System.IO.IOException", os.End, StringComparison.Ordinal);
    }

    [Fact]
    public void A_thrown_object_is_named_by_its_type()
    {
        Errors(null).Handle("mock-title");

        Assert.Equal("System.String", _end);
    }

    private UnhandledErrors Errors(string? folder) =>
        new("QKeyhold 1", OsTraits.Current) { Folder = folder, End = text => _end = text };

    private sealed class EndingTraits : PassThroughTraits
    {
        internal string? End { get; private set; }

        public override void EndAfterError(string text) => End = text;
    }

#pragma warning disable CA1032, CA1064 // Only these tests use it.
    private sealed class MuteException : Exception
#pragma warning restore CA1032, CA1064
    {
        public override string Message => throw new InvalidOperationException("mock");

        public override string? StackTrace => throw new InvalidOperationException("mock");
    }
}
