namespace QKeyhold.App.Config;

/// <summary>The saved settings.</summary>
/// <param name="Theme"><c>ui.theme</c>: the light or dark mode.</param>
/// <param name="DebugLogFile"><c>log.file</c>: write the debug log file.</param>
public sealed record Settings(ThemeMode Theme = ThemeMode.System, bool DebugLogFile = false);
