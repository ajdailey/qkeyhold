using Microsoft.Extensions.Logging;
using QKeyhold.App.I18n;

namespace QKeyhold.App.Controller;

/// <summary>
/// Warns once at the start when the drive of the settings folder cannot keep the program's files
/// from other accounts. The program goes on.
/// </summary>
/// <param name="services">The settings folder, and the system that knows its drive.</param>
/// <param name="notice">Shows a text; called on the UI thread.</param>
internal sealed class DriveCheck(AppServices services, Action<string> notice)
{
    /// <summary>Starts the check on a worker, as a network drive can take long to answer.</summary>
    internal void Start() => services.Workers.TryStart("check-drives", _ =>
        {
            Check();
            return Task.CompletedTask;
        });

    private void Check()
    {
        var folder = services.Location.Folder;
        if (services.Os.StoresAccess(folder))
        {
            return;
        }
        services
            .Logs.CreateLogger<DriveCheck>()
            .LogWarning(
                "Other accounts may be able to read the files in {Folder}: the drive stores no access rights",
                folder
            );
        services.Ui.Post("drive-notice", () =>
            notice(Messages.Format(UiText.NoticeNoAccessRights, folder))
        );
    }
}
