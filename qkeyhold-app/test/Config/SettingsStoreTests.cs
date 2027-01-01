using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.App.Config;
using QKeyhold.Core.Logging;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.App.Tests.Config;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void A_missing_file_gives_the_defaults_and_is_not_created()
    {
        Assert.Equal(new Settings(), Create().Load());
        Assert.Empty(Directory.GetFiles(_folder.Path));
    }

    [Fact]
    public void Changes_survive_a_restart_and_unknown_keys_stay()
    {
        Write("version=1\n# note\nfuture.key=a=b\n");
        var store = Create();
        store.Load();

        Assert.True(store.Update(_ => new Settings(ThemeMode.Light, DebugLogFile: true)));

        Assert.Equal(new Settings(ThemeMode.Light, DebugLogFile: true), Create().Load());
        Assert.Contains("future.key=a=b\n", Read(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_value_that_does_not_parse_gives_that_default_only()
    {
        Write("version=1\nui.theme=purple\nlog.file=true\n");

        Assert.Equal(new Settings(ThemeMode.System, DebugLogFile: true), Create().Load());
    }

    [Fact]
    public void Layout_and_recent_files_come_back_and_a_shorter_list_leaves_no_rest()
    {
        var layout = new LayoutSettings(DetailsPlace.Below, 1, 9999, 100);
        var store = Create();
        store.Load();
        store.Update(settings =>
            settings with
            {
                Layout = layout,
                Recent = ["/a\nlog.file=true", "/b", "/c"],
            }
        );

        var loaded = Create().Load();
        Assert.Equal(layout.Bounded(), loaded.Layout);
        Assert.Equal((40, 4000), (loaded.Layout.GroupsWidth, loaded.Layout.DetailsWidth));
        Assert.Equal(["/a\nlog.file=true", "/b", "/c"], loaded.Recent);
        Assert.False(loaded.DebugLogFile);
        store.Update(settings => settings with { Recent = ["/c"] });
        Assert.Equal(["/c"], Create().Load().Recent);
        Assert.DoesNotContain("recent.2", Read(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_size_or_place_that_cannot_be_gives_the_default_and_no_path_is_logged()
    {
        Write(
            "version=1\nlayout.groups-width=39\nlayout.details-width=4001\nlayout.address-width=x\n"
                + "layout.changed-width=50\nlayout.details=above\nrecent.1=/mock%zz\nrecent.2=/b\n"
        );
        var recent = new RecentLog();
        using var logs = new LogHub(
            TextWriter.Null,
            LogLevel.Warning,
            recent,
            new LogFile(_folder.File("logs"), OsTraits.Current)
        );

        var settings = new SettingsStore(
            _folder.Path,
            OsTraits.Current,
            logs.CreateLogger<SettingsStore>()
        ).Load();

        Assert.Equal(new LayoutSettings() with { ChangedWidth = 50 }, settings.Layout);
        Assert.Equal(["/b"], settings.Recent);
        var log = string.Join('\n', recent.Snapshot());
        Assert.Contains("recent.1", log, StringComparison.Ordinal);
        Assert.DoesNotContain("/mock%zz", log, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("version=2\nui.theme=dark\n")]
    [InlineData("ui.theme=dark\n")]
    [InlineData("version=1\nnot a setting\n")]
    public void An_invalid_file_gives_the_defaults_and_the_next_save_keeps_a_copy(string text)
    {
        Write(text);
        var store = Create();

        Assert.Equal(new Settings(), store.Load());
        Assert.True(store.Update(settings => settings with { Theme = ThemeMode.Light }));

        Assert.Equal(text, File.ReadAllText(_folder.File(SettingsStore.FileName + ".invalid")));
        Assert.Equal(ThemeMode.Light, Create().Load().Theme);
    }

    [Fact]
    public void An_invalid_file_the_user_deletes_does_not_block_later_saves()
    {
        Write("not a setting");
        var store = Create();
        store.Load();
        File.Delete(_folder.File(SettingsStore.FileName));

        Assert.True(store.Update(settings => settings with { Theme = ThemeMode.Light }));

        Assert.Equal(ThemeMode.Light, Create().Load().Theme);
    }

    [Fact]
    public void An_invalid_file_deleted_with_its_folder_does_not_block_later_saves()
    {
        var folder = Directory.CreateDirectory(_folder.File("own")).FullName;
        File.WriteAllText(Path.Combine(folder, SettingsStore.FileName), "not a setting");
        var store = new SettingsStore(folder, OsTraits.Current, NullLogger.Instance);
        store.Load();
        Directory.Delete(folder, recursive: true);

        Assert.True(store.Update(settings => settings with { Theme = ThemeMode.Light }));
    }

    [Fact]
    public void The_times_of_lock_and_clipboard_are_saved()
    {
        var chosen = new PrivacySettings(0, false, false, 0);

        Assert.True(Create().Update(settings => settings with { Privacy = chosen }));

        Assert.Equal(chosen, Create().Load().Privacy);
    }

    /// <summary>A lock that never comes must be the choice of the user, not a mistake in the file.</summary>
    [Theory]
    [InlineData("lock.idle-minutes=-1")]
    [InlineData("lock.idle-minutes=1441")]
    [InlineData("lock.idle-minutes=never")]
    [InlineData("lock.on-sleep=no")]
    [InlineData("lock.with-session=0")]
    [InlineData("clipboard.clear-seconds=3601")]
    [InlineData("clipboard.clear-seconds=99999999999")]
    [InlineData("clipboard.clear-seconds=")]
    public void A_time_that_makes_no_sense_gives_the_default(string line)
    {
        Write($"version=1\n{line}\n");

        Assert.Equal(new PrivacySettings(), Create().Load().Privacy);
        Assert.Equal(new PrivacySettings(10, true, true, 15), new PrivacySettings());
    }

    [Fact]
    public void A_file_over_the_limit_gives_the_defaults()
    {
        Write("version=1\nui.theme=dark\n#" + new string('x', 1024 * 1024));

        Assert.Equal(new Settings(), Create().Load());
    }

    [Fact]
    public void A_file_without_an_end_is_not_read_to_one()
    {
        Assert.SkipUnless(File.Exists("/dev/zero"), "Only Unix has such a file");
        File.CreateSymbolicLink(_folder.File(SettingsStore.FileName), "/dev/zero");

        Assert.Equal(new Settings(), Create().Load());
    }

    [Fact]
    public void A_refused_value_is_cut_in_the_log()
    {
        Write("version=1\nui.theme=" + new string('x', 10_000) + "\n");
        var recent = new RecentLog();
        var file = new LogFile(_folder.File("logs"), OsTraits.Current);
        using var logs = new LogHub(TextWriter.Null, LogLevel.Warning, recent, file);

        new SettingsStore(_folder.Path, OsTraits.Current, logs.CreateLogger("test")).Load();

        var record = Assert.Single(recent.Snapshot());
        Assert.Contains(
            "ui.theme=" + new string('x', 100) + " ",
            $"{record}",
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void A_failed_save_reports_false_and_the_change_applies()
    {
        var file = _folder.File("occupied");
        File.WriteAllText(file, "");
        var store = new SettingsStore(file, OsTraits.Current, NullLogger.Instance);

        Assert.False(store.Update(settings => settings with { Theme = ThemeMode.Dark }));
        Assert.Equal(ThemeMode.Dark, store.Current.Theme);
    }

    private SettingsStore Create() => new(_folder.Path, OsTraits.Current, NullLogger.Instance);

    private string Read() => File.ReadAllText(_folder.File(SettingsStore.FileName));

    private void Write(string text) =>
        File.WriteAllText(_folder.File(SettingsStore.FileName), text);
}
