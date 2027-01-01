using QKeyhold.App.I18n;
using QKeyhold.Core.Config;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.App.About;

/// <summary>What the About dialog shows and an issue report starts with.</summary>
/// <param name="Version">The program's version.</param>
/// <param name="Runtime">The .NET runtime.</param>
/// <param name="System">The operating system and processor.</param>
/// <param name="Toolkit">The UI toolkit.</param>
/// <param name="Settings">The settings folder and why it was chosen.</param>
public sealed record AboutInfo(
    string Version,
    string Runtime,
    string System,
    string Toolkit,
    SettingsLocation Settings
)
{
    /// <summary>The project's page. Pages open only when the user asks for one.</summary>
    public static readonly Uri ProjectPage = new("https://github.com/ajdailey/qkeyhold");

    /// <summary>The project's issue page.</summary>
    public static readonly Uri IssuesPage = new(ProjectPage + "/issues");

    /// <summary>The latest release's page.</summary>
    public static readonly Uri ReleasesPage = new(ProjectPage + "/releases/latest");

    private static readonly string[] _notices = ["LICENSE", "NOTICE", "Tabler Icons"];

    /// <summary>Collects the details of the running program.</summary>
    /// <param name="toolkit">The UI toolkit's name and version.</param>
    /// <param name="settings">The settings folder.</param>
    public static AboutInfo Collect(string toolkit, SettingsLocation settings) =>
        new(AppInfo.Version, OsTraits.Runtime, OsTraits.Description, toolkit, settings);

    /// <summary>The version and environment, one fact per line.</summary>
    public string Details()
    {
        var mode = Settings.Mode switch
        {
            SettingsMode.Requested => UiText.SettingsRequested,
            SettingsMode.Portable => UiText.SettingsPortable,
            _ => UiText.SettingsUser,
        };
        return string.Join(
            Environment.NewLine,
            Messages.Format(UiText.DetailsVersion, Version),
            Messages.Format(UiText.DetailsRuntime, Runtime),
            Messages.Format(UiText.DetailsSystem, System),
            Messages.Format(UiText.DetailsToolkit, Toolkit),
            Messages.Format(UiText.DetailsSettings, Settings.Folder, Messages.Get(mode))
        );
    }

    /// <summary>Reads the license and notice files the build embeds.</summary>
    public static string Licenses() =>
        string.Join(Environment.NewLine, _notices.Select(ReadNotice));

    private static string ReadNotice(string name)
    {
        using var stream = typeof(AboutInfo).Assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return $"==== {name} ===={Environment.NewLine}{Environment.NewLine}{reader.ReadToEnd()}";
    }
}
