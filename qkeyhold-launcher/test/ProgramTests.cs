using System.Diagnostics;
using System.Runtime.InteropServices;
using QKeyhold.App.I18n;

namespace QKeyhold.Launcher.Tests;

public sealed class ProgramTests : IDisposable
{
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    public void Dispose()
    {
        _output.Dispose();
        _error.Dispose();
    }

    [Fact]
    public void Help_prints_the_usage_and_opens_no_window()
    {
        Assert.Equal(0, Run("--help"));
        Assert.StartsWith("Usage: qkeyhold", _output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Version_prints_the_name_and_version()
    {
        Assert.Equal(0, Run("--version"));
        Assert.Matches(@"^QKeyhold \d+\.\d+\.\d+", _output.ToString());
    }

    [Fact]
    public void An_unknown_option_exits_2_with_the_message_on_standard_error()
    {
        Assert.Equal(Program.UsageError, Run("--nope"));
        Assert.Contains("--nope", _error.ToString(), StringComparison.Ordinal);
        Assert.Empty(_output.ToString());
    }

    [Fact]
    public void Without_options_the_window_decides_the_status() =>
        Assert.Equal(7, Program.Run([], _output, _error, _ => 7));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_start_that_fails_tells_why_with_and_without_a_window(bool hasWindow)
    {
        string? shown = null;

        var status = StartFailure.Report("mock reason", _error, message =>
        {
            shown = message;
            if (!hasWindow)
            {
                throw new InvalidOperationException("mock display");
            }
        });

        Assert.Equal((StartFailure.Status, "mock reason"), (status, shown));
        Assert.Equal("mock reason" + Environment.NewLine, _error.ToString());
    }

    /// <summary>
    /// Never with an empty value: .NET then takes the account's real folder.
    /// </summary>
    [Theory]
    [InlineData("missing")]
    [InlineData("/mock/missing")]
    public async Task Without_a_home_folder_the_program_ends_with_a_message(string home)
    {
        using var folder = new TemporaryFolder();

        await FailsAsync(folder, home, display: null, UiText.StartNoHome, ownConfig: false);

        Assert.Empty(Directory.GetFileSystemEntries(folder.Path));
    }

    [Fact]
    public async Task A_settings_folder_that_is_a_file_ends_with_a_message()
    {
        using var folder = new TemporaryFolder();
        var file = folder.File("file");
        File.WriteAllText(file, "mock");

        await FailsAsync(
            folder,
            folder.Path,
            display: null,
            UiText.StartBadSettings,
            options: ["--settings", file]
        );

        Assert.Equal([file], Directory.GetFileSystemEntries(folder.Path));
        Assert.Equal("mock", File.ReadAllText(file));
    }

    /// <summary>No display named, and one that does not exist.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(":64999")]
    public async Task Without_a_display_the_program_ends_with_a_message(string? display)
    {
        using var folder = new TemporaryFolder();
        var home = Directory.CreateDirectory(folder.File("home")).FullName;

        await FailsAsync(folder, home, display, UiText.StartNoDisplay);

        // No crash file either: nothing is wrong with the program.
        Assert.Equal([home], Directory.GetFileSystemEntries(folder.Path));
        Assert.Empty(Directory.GetFileSystemEntries(home));
    }

    [Fact]
    public void Another_failure_is_not_taken_for_a_missing_display()
    {
        const string text = "XOpenDisplay failed";
#pragma warning disable CA2201 // The toolkit throws this type.
        Assert.True(StartFailure.IsMissingDisplay(new Exception(text)));

        Assert.False(StartFailure.IsMissingDisplay(new Exception("mock failure")));
        Assert.False(StartFailure.IsMissingDisplay(new Exception(text + " later")));
        Assert.False(StartFailure.IsMissingDisplay(new InvalidOperationException(text)));
        Assert.False(StartFailure.IsMissingDisplay(new Exception("mock", new Exception(text))));
#pragma warning restore CA2201
    }

    /// <summary>Runs the program itself and expects one message and nothing else.</summary>
    private static async Task FailsAsync(
        TemporaryFolder folder,
        string home,
        string? display,
        UiText message,
        bool ownConfig = true,
        params string[] options
    )
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only here a test can take the display away.");
        var start = new ProcessStartInfo(
            Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", "dotnet"),
            ["exec", typeof(Program).Assembly.Location, .. options]
        )
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = folder.Path,
        };
        start.Environment["HOME"] = home;
        start.Environment.Remove("XDG_CONFIG_HOME");
        if (ownConfig)
        {
            start.Environment["XDG_CONFIG_HOME"] = folder.File("config");
        }
        start.Environment.Remove("DISPLAY");
        start.Environment.Remove("WAYLAND_DISPLAY");
        if (display is not null)
        {
            start.Environment["DISPLAY"] = display;
        }
        using var process = Process.Start(start)!;
        try
        {
            process.StandardInput.Close();
            var texts = await Task.WhenAll(
                    process.StandardOutput.ReadToEndAsync(CancellationToken.None),
                    process.StandardError.ReadToEndAsync(CancellationToken.None)
                )
                .Bounded();
            await process.WaitForExitAsync(CancellationToken.None).Bounded();

            Assert.Equal("", texts[0]);
            Assert.Equal(Messages.Get(message) + "\n", texts[1]);
            Assert.Equal(StartFailure.Status, process.ExitCode);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None).Bounded();
            }
        }
    }

    private int Run(string argument) =>
        Program.Run([argument], _output, _error, _ =>
            throw new InvalidOperationException("A window was opened")
        );
}
