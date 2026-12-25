using Microsoft.Extensions.Logging;
using QKeyhold.App.Cli;

namespace QKeyhold.App.Tests.Cli;

public sealed class CommandLineTests
{
    [Fact]
    public void No_arguments_open_the_window() =>
        Assert.Equal(new CommandLine(CommandAction.OpenWindow), CommandLine.Parse([]));

    [Theory]
    [InlineData("-h", CommandAction.ShowHelp)]
    [InlineData("--help", CommandAction.ShowHelp)]
    [InlineData("-v", CommandAction.ShowVersion)]
    [InlineData("--version", CommandAction.ShowVersion)]
    public void Information_options_choose_the_action(string option, CommandAction action) =>
        Assert.Equal(action, CommandLine.Parse([option]).Action);

    [Fact]
    public void Settings_takes_a_folder_with_spaces()
    {
        var parsed = CommandLine.Parse(["--settings", "my folder"]);

        Assert.Equal(new CommandLine(CommandAction.OpenWindow, "my folder"), parsed);
    }

    [Theory]
    [InlineData("error", LogLevel.Error)]
    [InlineData("warn", LogLevel.Warning)]
    [InlineData("info", LogLevel.Information)]
    [InlineData("1", LogLevel.Information)]
    [InlineData("2", LogLevel.Debug)]
    [InlineData("trace", LogLevel.Trace)]
    public void Debug_sets_the_level(string value, LogLevel level) =>
        Assert.Equal(level, CommandLine.Parse(["-d", value]).Level);

    [Fact]
    public void Log_writes_the_debug_log_file() =>
        Assert.True(CommandLine.Parse(["--log"]).DebugLogFile);

    /// <summary>The message goes to a console, which would act on them.</summary>
    [Fact]
    public void An_error_shows_no_control_characters_of_the_argument() =>
        Assert.Equal("Unexpected argument: b_[31m_", CommandLine.Parse(["b\e[31m\u202e"]).Error);

    [Fact]
    public void An_unknown_level_is_an_error() =>
        Assert.Equal("Unknown log level: loud", CommandLine.Parse(["-d", "loud"]).Error);

    [Theory]
    [InlineData("--debug")]
    [InlineData("--settings")]
    [InlineData("--settings", "")]
    [InlineData("--unknown")]
    [InlineData("two words")]
    [InlineData("mock.kdbx")]
    [InlineData("-host")]
    public void An_error_names_the_argument(params string[] arguments)
    {
        var parsed = CommandLine.Parse(arguments);

        Assert.Equal(CommandAction.Fail, parsed.Action);
        Assert.Contains(arguments[0], parsed.Error, StringComparison.Ordinal);
    }
}
