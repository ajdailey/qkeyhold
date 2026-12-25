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
