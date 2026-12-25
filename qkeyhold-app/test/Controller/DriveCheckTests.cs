using QKeyhold.App.Controller;
using QKeyhold.App.I18n;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.App.Tests.Controller;

public sealed class DriveCheckTests
{
    [Fact]
    public void A_drive_without_access_rights_gives_one_notice_and_one_warning()
    {
        using var services = new Services(new MockDrive(keepsAccess: false));
        var view = new FakeMainView();

        _ = new MainController(view, services.App);
        // The warning's marker and the notice.
        services.Ui.RunNext();
        services.Ui.RunNext();

        Assert.Equal(Messages.Format(UiText.NoticeNoAccessRights, services.Settings), view.Notice);
        Assert.True(view.WarningMarker);
        Assert.Contains(
            services.Settings,
            Assert.Single(services.App.Recent.Snapshot()),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task Other_drives_give_no_notice()
    {
        using var services = new Services(new MockDrive(keepsAccess: true));

        _ = new MainController(new FakeMainView(), services.App);
        Assert.Empty(await services.App.Workers.CloseAsync(TestSettings.Bound));

        Assert.Empty(services.App.Recent.Snapshot());
        Assert.False(services.Ui.TryRunNext());
    }

    /// <param name="keepsAccess">False for a drive without access rights.</param>
    private sealed class MockDrive(bool keepsAccess) : UnixTraits
    {
        public override string UserSettings(Func<string, string?> environment, string home) => home;

        public override bool StoresAccess(string folder) => keepsAccess;
    }
}
