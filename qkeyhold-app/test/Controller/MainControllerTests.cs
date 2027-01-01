using Microsoft.Extensions.Logging;
using QKeyhold.App.About;
using QKeyhold.App.Command;
using QKeyhold.App.Config;
using QKeyhold.App.Controller;
using QKeyhold.App.I18n;

namespace QKeyhold.App.Tests.Controller;

public sealed class MainControllerTests : IDisposable
{
    private readonly Services _services = new();
    private readonly FakeMainView _view = new();

    public MainControllerTests() => _ = new MainController(_view, _services.App);

    public void Dispose() => _services.Dispose();

    [Fact]
    public void The_title_is_the_program_name() => Assert.Equal("QKeyhold", _view.Title);

    [Fact]
    public void Exit_closes_the_window()
    {
        _view.Choose(CommandId.Exit);

        Assert.True(_view.IsClosed);
    }

    [Fact]
    public void A_request_to_close_closes_the_window()
    {
        _view.RequestClose();

        Assert.True(_view.IsClosed);
    }

    [Fact]
    public async Task A_theme_applies_at_once_and_is_saved()
    {
        _view.Choose(CommandId.ThemeDark);

        Assert.Equal(ThemeMode.Dark, _view.Theme);
        Assert.Empty(await _services.App.Workers.CloseAsync(TestSettings.Bound));
        Assert.Contains("ui.theme=dark", ReadSettings(), StringComparison.Ordinal);
        Assert.Empty(_view.Busy);
    }

    [Fact]
    public void About_shows_version_settings_folder_and_licenses()
    {
        ChooseAndFinish(CommandId.About);

        Assert.Equal(AppInfo.Version, _view.About!.Version);
        Assert.Contains(_services.Settings, _view.About.Details(), StringComparison.Ordinal);
        Assert.Contains("Fake 1.0", _view.About.Details(), StringComparison.Ordinal);
        Assert.Contains("Apache License", _view.Licenses, StringComparison.Ordinal);
        Assert.Equal([true, false], _view.Busy);
    }

    [Fact]
    public void Debug_log_file_starts_and_stops_and_is_saved()
    {
        ChooseAndFinish(CommandId.DebugLogFile);

        Assert.True(_view.Marks[CommandId.DebugLogFile]);
        Assert.Contains("qkeyhold.log", _view.Notice, StringComparison.Ordinal);
        Assert.Contains("log.file=true", ReadSettings(), StringComparison.Ordinal);

        ChooseAndFinish(CommandId.DebugLogFile);

        Assert.False(_view.Marks[CommandId.DebugLogFile]);
        Assert.Contains("log.file=false", ReadSettings(), StringComparison.Ordinal);
    }

    [Fact]
    public void Debug_log_file_that_cannot_open_stays_off_with_a_notice()
    {
        Directory.CreateDirectory(_services.Settings);
        File.WriteAllText(Path.Combine(_services.Settings, "logs"), "a file, not a folder");

        _view.Choose(CommandId.DebugLogFile);
        // The warning's marker and the result.
        _services.Ui.RunNext();
        _services.Ui.RunNext();

        Assert.False(_view.Marks[CommandId.DebugLogFile]);
        Assert.Equal(Messages.Get(UiText.NoticeLogFileFailed), _view.Notice);
    }

    [Theory]
    [InlineData(CommandId.OpenLogFolder, "logs")]
    [InlineData(CommandId.OpenSettingsFolder, "")]
    public void A_folder_is_created_then_opened(CommandId command, string name)
    {
        ChooseAndFinish(command);

        Assert.Equal(Path.Combine(_services.Settings, name), _view.Folder);
        Assert.True(Directory.Exists(_view.Folder));
        Assert.Null(_view.Notice);
    }

    [Fact]
    public void A_folder_that_cannot_be_created_gives_a_notice_without_the_systems_text()
    {
        Directory.CreateDirectory(_services.Settings);
        var folder = Path.Combine(_services.Settings, "logs");
        File.WriteAllText(folder, "a file, not a folder");

        _view.Choose(CommandId.OpenLogFolder);
        // The warning's marker and the result.
        _services.Ui.RunNext();
        _services.Ui.RunNext();

        Assert.Null(_view.Folder);
        Assert.Equal(Messages.Format(UiText.NoticeFolderFailed, folder), _view.Notice);
    }

    [Fact]
    public void A_warning_marks_the_status_bar_until_the_log_is_shown()
    {
        _services.App.Logs.CreateLogger("Test").LogWarning("odd");
        _services.Ui.RunNext();
        Assert.True(_view.WarningMarker);

        _view.Choose(CommandId.ShowLog);

        Assert.False(_view.WarningMarker);
        Assert.EndsWith("odd", _view.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Report_an_issue_copies_the_details_and_opens_the_page()
    {
        _view.Choose(CommandId.ReportIssue);

        Assert.StartsWith("QKeyhold ", _view.Copied, StringComparison.Ordinal);
        Assert.Equal(AboutInfo.IssuesPage, _view.Page);
    }

    [Fact]
    public void An_issue_whose_details_are_not_copied_says_so()
    {
        _view.CannotCopy = true;

        _view.Choose(CommandId.ReportIssue);

        Assert.Equal(Messages.Get(UiText.NoticeNotCopied), _view.Notice);
    }

    [Fact]
    public void A_page_nothing_opens_gives_a_notice()
    {
        _view.LaunchFails = true;

        _view.Choose(CommandId.CheckForUpdates);

        Assert.Equal(AboutInfo.ReleasesPage, _view.Page);
        Assert.Contains(_view.Page!.ToString(), _view.Notice, StringComparison.Ordinal);
    }

    [Fact]
    public void A_result_after_the_window_closed_is_dropped()
    {
        _view.Choose(CommandId.About);
        _view.CloseNow();
        _services.Ui.RunNext();

        Assert.Null(_view.About);
    }

    [Fact]
    public void Every_menu_command_is_handled()
    {
        foreach (
            var command in Enum.GetValues<CommandId>()
                .Except([CommandId.Exit])
                .Where(command => !MenuTable.IsForDatabases(command))
        )
        {
            var fresh = new FakeMainView();
            _ = new MainController(fresh, _services.App);
            fresh.Choose(command);
            Assert.True(
                fresh.Busy.Count > 0
                    || fresh.Text is not null
                    || fresh.Page is not null
                    || fresh.Notice is not null
                    || fresh.Preferences is not null
                    || fresh.Marks.GetValueOrDefault(command)
                    || command.ToString().StartsWith("Theme", StringComparison.Ordinal),
                $"{command} did nothing"
            );
        }
    }

    private void ChooseAndFinish(CommandId command)
    {
        _view.Choose(command);
        _services.Ui.RunNext();
    }

    private string ReadSettings() =>
        File.ReadAllText(Path.Combine(_services.Settings, SettingsStore.FileName));
}
