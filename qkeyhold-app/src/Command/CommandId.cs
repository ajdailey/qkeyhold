namespace QKeyhold.App.Command;

/// <summary>What the user can choose in the main window.</summary>
public enum CommandId
{
    /// <summary>Ends the program.</summary>
    Exit,

    /// <summary>Follows the system's light or dark mode.</summary>
    ThemeSystem,

    /// <summary>Uses the light theme.</summary>
    ThemeLight,

    /// <summary>Uses the dark theme.</summary>
    ThemeDark,

    /// <summary>Shows the command-line options.</summary>
    CommandLineOptions,

    /// <summary>Shows the recent log lines.</summary>
    ShowLog,

    /// <summary>Starts or stops the debug log file.</summary>
    DebugLogFile,

    /// <summary>Opens the log folder in the file manager.</summary>
    OpenLogFolder,

    /// <summary>Opens the settings folder in the file manager.</summary>
    OpenSettingsFolder,

    /// <summary>Copies the program's details and opens the issue page.</summary>
    ReportIssue,

    /// <summary>Opens the page of the latest release.</summary>
    CheckForUpdates,

    /// <summary>Shows the About dialog.</summary>
    About,
}
