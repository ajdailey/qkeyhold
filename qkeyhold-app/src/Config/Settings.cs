namespace QKeyhold.App.Config;

/// <summary>The saved settings.</summary>
/// <param name="Theme"><c>ui.theme</c>: the light or dark mode.</param>
/// <param name="DebugLogFile"><c>log.file</c>: write the debug log file.</param>
public sealed record Settings(ThemeMode Theme = ThemeMode.System, bool DebugLogFile = false)
{
    /// <summary><c>layout.*</c>: the layout of an open database.</summary>
    public LayoutSettings Layout { get; init; } = new();

    /// <summary><c>lock.*</c> and <c>clipboard.*</c>: when content goes by itself.</summary>
    public PrivacySettings Privacy { get; init; } = new();

    /// <summary>
    /// <c>recent.1</c> and so on: the addresses of the databases opened last, the newest first. They are
    /// private.
    /// </summary>
    public IReadOnlyList<string> Recent { get; init; } = [];
}
