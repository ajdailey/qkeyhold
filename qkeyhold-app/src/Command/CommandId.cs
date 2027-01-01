namespace QKeyhold.App.Command;

/// <summary>What the user can choose in the main window.</summary>
public enum CommandId
{
    /// <summary>Lets the user choose a database to open.</summary>
    Open,

    /// <summary>Closes the selected tab.</summary>
    CloseTab,

    /// <summary>Locks the database of the selected tab.</summary>
    Lock,

    /// <summary>Locks every open database.</summary>
    LockAll,

    /// <summary>Selects the tab on the right, or the first one.</summary>
    NextTab,

    /// <summary>Selects the tab on the left, or the last one.</summary>
    PreviousTab,

    /// <summary>Shows the details right of the entries.</summary>
    DetailsRight,

    /// <summary>Shows the details below the entries.</summary>
    DetailsBelow,

    /// <summary>Opens the dialog with the preferences.</summary>
    Preferences,

    /// <summary>Goes to the field for the search.</summary>
    Search,

    /// <summary>Copies the password of the selected entry.</summary>
    CopyPassword,

    /// <summary>Copies the user name of the selected entry.</summary>
    CopyUserName,

    /// <summary>Copies the address of the selected entry.</summary>
    CopyAddress,

    /// <summary>Shows the password of the selected entry, or hides it again.</summary>
    ShowPassword,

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
