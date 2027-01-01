using System.Diagnostics;
using System.Text;
using QKeyhold.Core.Tests.Logging;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Util;

public sealed class WindowsEndTests
{
    [Fact]
    public void A_text_is_sent_whole_as_long_as_it_is_taken()
    {
        var text = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(0, 500)));
        var sent = new List<byte>();

        WindowsEnd.SendParts(text, part =>
        {
            sent.AddRange(part);
            return part.Length;
        });

        Assert.Equal(text, sent);
    }

    /// <summary>A pipe that nobody reads takes a part of it, then nothing.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void The_first_part_that_is_not_taken_whole_is_the_last(int taken)
    {
        var parts = 0;

        WindowsEnd.SendParts(new byte[5000], part => ++parts < 3 ? part.Length : taken);

        Assert.Equal(3, parts);
    }

    /// <summary>1 is a file, 2 a console, 3 a pipe and 0 unknown.</summary>
    [Theory]
    [InlineData(true, WindowsEnd.Pipe, true)]
    [InlineData(false, WindowsEnd.Pipe, false)]
    [InlineData(false, 0, true)]
    [InlineData(false, 1, true)]
    [InlineData(false, 2, true)]
    public void Only_a_pipe_that_would_wait_gets_no_text(bool isSet, uint kind, bool expected) =>
        Assert.Equal(expected, WindowsEnd.TakesText(isSet, kind));

    /// <summary>A text longer than a pipe holds would otherwise keep the program from ending.</summary>
    [Fact]
    public async Task It_ends_also_when_nobody_reads_its_errors() =>
        Assert.StartsWith(
            "mmm",
            await EndUnreadAsync(nameof(CrashProgram.Ends_with_a_long_text)),
            StringComparison.Ordinal
        );

    /// <summary>Windows refuses the mode that does not wait for a pipe with unread data.</summary>
    [Theory]
    [InlineData(nameof(CrashProgram.Ends_with_a_full_pipe))]
    [InlineData(nameof(CrashProgram.Ends_with_a_full_pipe_and_a_long_text))]
    public async Task It_ends_without_its_text_when_the_pipe_is_full(string method) =>
        Assert.Equal(new string('f', CrashProgram.PipeSize), await EndUnreadAsync(method));

    /// <summary>Runs a program of Windows whose errors are read only once it has ended.</summary>
    /// <returns>Its errors.</returns>
    private static async Task<string> EndUnreadAsync(string method)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Ends a program of Windows.");
        var start = ChildTest.Program(typeof(CrashProgram), method);
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        start.Environment["DOTNET_EnableDiagnostics"] = "0";
        // Not through ChildProcess, which reads from the start.
        using var process = Process.Start(start)!;
        try
        {
            await process
                .WaitForExitAsync(TestContext.Current.CancellationToken)
                .WaitAsync(TestSettings.ProcessBound, TestContext.Current.CancellationToken);

            Assert.Equal(WindowsEnd.Code, process.ExitCode);
            return await process.StandardError.ReadToEndAsync(
                TestContext.Current.CancellationToken
            );
        }
        finally
        {
            process.Kill(entireProcessTree: true);
        }
    }
}
