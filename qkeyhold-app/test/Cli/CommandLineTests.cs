using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using QKeyhold.App.Cli;
using QKeyhold.App.I18n;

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
        Assert.StartsWith(
            "Unexpected argument: b_[31m_\n",
            CommandLine.Parse(["b\e[31m\u202e"]).Error,
            StringComparison.Ordinal
        );

    [Fact]
    public void An_unknown_level_is_an_error_that_names_the_levels()
    {
        var error = CommandLine.Parse(["-d", "loud"]).Error;

        Assert.StartsWith(
            "Unknown log level: loud\nUse error, warn, info, debug or trace, or 1 (info), 2 (debug) or 3 (trace).\n",
            error,
            StringComparison.Ordinal
        );
        string[] levels = ["error", "warn", "info", "debug", "trace", "1", "2", "3"];
        Assert.All(levels, level => Assert.Null(CommandLine.Parse(["-d", level]).Error));
    }

    [Fact]
    public void The_help_names_the_default_level()
    {
        var name = Regex
            .Match(
                Messages.Get(UiText.CliUsage),
                @"The default is (\w+)",
                RegexOptions.NonBacktracking
            )
            .Groups[1]
            .Value;

        var named = CommandLine.Parse(["-d", name]);

        // Arguments with an error have the default level too.
        Assert.Null(named.Error);
        Assert.Equal(CommandLine.Parse([]).Level, named.Level);
    }

    [Theory]
    [InlineData("--debug")]
    [InlineData("--settings")]
    [InlineData("--settings", "")]
    [InlineData("--unknown")]
    [InlineData("two words")]
    [InlineData("mock.kdbx")]
    [InlineData("-host")]
    [InlineData("--debug", "loud")]
    public void An_error_names_the_argument_and_the_help(params string[] arguments)
    {
        var parsed = CommandLine.Parse(arguments);

        Assert.Equal(CommandAction.Fail, parsed.Action);
        Assert.Contains(
            arguments[^1] is "loud" ? "loud" : arguments[0],
            parsed.Error,
            StringComparison.Ordinal
        );
        Assert.EndsWith("qkeyhold --help", parsed.Error, StringComparison.Ordinal);
    }
}
