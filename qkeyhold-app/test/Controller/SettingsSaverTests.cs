using Microsoft.Extensions.Logging;
using QKeyhold.App.Config;
using QKeyhold.App.Controller;

namespace QKeyhold.App.Tests.Controller;

public sealed class SettingsSaverTests : IDisposable
{
    private readonly Services _services = new();
    private int _failures;

    public void Dispose() => _services.Dispose();

    [Fact]
    public async Task A_change_that_throws_is_reported_and_later_ones_are_saved()
    {
        var saver = new SettingsSaver(
            _services.App.Workers,
            _services.Ui,
            _services.App.Settings,
            _services.App.Logs.CreateLogger<SettingsSaver>(),
            () => _failures++
        );

        saver.Save(_ => throw new InvalidOperationException("mock"));
        await Wait.Until(() => _services.Ui.TryRunNext() && _failures == 1, "the failure");
        saver.Save(settings => settings with { Theme = ThemeMode.Dark });

        await Wait.Until(
            () => _services.App.Settings.Current.Theme == ThemeMode.Dark,
            "the saved theme"
        );
    }
}
