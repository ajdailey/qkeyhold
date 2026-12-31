namespace QKeyhold.App.I18n;

/// <summary>Every text a user sees; each constant names an entry in <c>Messages.resx</c>.</summary>
public enum UiText
{
    /// <summary>The File menu.</summary>
    MenuFile,

    /// <summary>The Help menu.</summary>
    MenuHelp,

    /// <summary>The About dialog's title.</summary>
    AboutTitle,

    /// <summary>What the program is, in one line.</summary>
    AboutSummary,

    /// <summary>The license line.</summary>
    AboutLicense,

    /// <summary>The button that closes a dialog.</summary>
    ButtonClose,

    /// <summary>The main window without an open database.</summary>
    MainEmpty,

    /// <summary>The <c>--help</c> text.</summary>
    CliUsage,

    /// <summary>An unknown option; 0 is the option.</summary>
    CliUnknownOption,

    /// <summary>An option without its value; 0 is the option.</summary>
    CliMissingValue,

    /// <summary>An argument that is not an option; 0 is the argument.</summary>
    CliUnexpectedArgument,

    /// <summary>The View menu.</summary>
    MenuView,

    /// <summary>View, Theme.</summary>
    MenuTheme,

    /// <summary>Ends the program.</summary>
    CommandExit,

    /// <summary>Follow the system's mode.</summary>
    CommandThemeSystem,

    /// <summary>Light mode.</summary>
    CommandThemeLight,

    /// <summary>Dark mode.</summary>
    CommandThemeDark,

    /// <summary>Shows the command-line options.</summary>
    CommandCommandLineOptions,

    /// <summary>Shows the recent log lines.</summary>
    CommandShowLog,

    /// <summary>Switches the debug log file.</summary>
    CommandDebugLogFile,

    /// <summary>Opens the log folder.</summary>
    CommandOpenLogFolder,

    /// <summary>Opens the settings folder.</summary>
    CommandOpenSettingsFolder,

    /// <summary>Opens the issue page.</summary>
    CommandReportIssue,

    /// <summary>Opens the latest release's page.</summary>
    CommandCheckForUpdates,

    /// <summary>Shows the About dialog.</summary>
    CommandAbout,

    /// <summary>The copyright line.</summary>
    AboutCopyright,

    /// <summary>The name and version; 0 is the version.</summary>
    DetailsVersion,

    /// <summary>The runtime; 0 is its name and version.</summary>
    DetailsRuntime,

    /// <summary>The operating system; 0 describes it.</summary>
    DetailsSystem,

    /// <summary>The UI toolkit; 0 is its name and version.</summary>
    DetailsToolkit,

    /// <summary>The settings folder; 0 is the folder, 1 why it was chosen.</summary>
    DetailsSettings,

    /// <summary>The folder came from the command line.</summary>
    SettingsRequested,

    /// <summary>The folder is the program's own.</summary>
    SettingsPortable,

    /// <summary>The folder is the user's own.</summary>
    SettingsUser,

    /// <summary>The license window's title.</summary>
    LicensesTitle,

    /// <summary>The command-line options window's title.</summary>
    CommandLineTitle,

    /// <summary>The log window's title.</summary>
    ShowLogTitle,

    /// <summary>The log window without a line.</summary>
    ShowLogEmpty,

    /// <summary>The status bar's link to new warnings.</summary>
    StatusWarnings,

    /// <summary>Explains the link.</summary>
    StatusWarningsTip,

    /// <summary>Accepts a dialog.</summary>
    ButtonOk,

    /// <summary>Copies a window's text.</summary>
    ButtonCopy,

    /// <summary>Copies the About details.</summary>
    ButtonCopyDetails,

    /// <summary>Shows the license notices.</summary>
    ButtonLicenses,

    /// <summary>The debug log started; 0 is the file.</summary>
    NoticeLogFileOn,

    /// <summary>The debug log stopped.</summary>
    NoticeLogFileOff,

    /// <summary>The debug log could not start.</summary>
    NoticeLogFileFailed,

    /// <summary>A folder could not be created; 0 is the folder.</summary>
    NoticeFolderFailed,

    /// <summary>No application took a folder or page; 0 names it.</summary>
    NoticeNotOpened,

    /// <summary>The details are on the clipboard.</summary>
    NoticeIssueDetails,

    /// <summary>The settings file could not be written.</summary>
    NoticeNotSaved,

    /// <summary>The clipboard did not take a text.</summary>
    NoticeNotCopied,

    /// <summary>A log level that is not known; 0 is the value.</summary>
    CliBadLevel,

    /// <summary>Leaves a dialog without a change.</summary>
    ButtonCancel,

    /// <summary>Closes the window after a question.</summary>
    ButtonCloseWindow,

    /// <summary>The title of the question before the window closes.</summary>
    CloseWindowTitle,

    /// <summary>The title of the message that the program cannot start.</summary>
    StartFailedTitle,

    /// <summary>The account has no usable home folder.</summary>
    StartNoHome,

    /// <summary>The folder of <c>--settings</c> cannot be one.</summary>
    StartBadSettings,

    /// <summary>The X display is missing or does not answer.</summary>
    StartNoDisplay,

    /// <summary>A drive does not store who may read a file; 0 is the folder.</summary>
    NoticeNoAccessRights,

    /// <summary>The name of the switch that shows a hidden text.</summary>
    SecretShow,

    /// <summary>Pastes into a hidden field.</summary>
    SecretPaste,

    /// <summary>For a screen reader: a hidden field shows its text.</summary>
    SecretShown,

    /// <summary>A warning beside a hidden field.</summary>
    SecretCapsLock,

    /// <summary>A hidden field refused a text; 0 is its largest length.</summary>
    SecretTooLong,

    /// <summary>A hidden field refused a paste.</summary>
    SecretSeveralLines,

    /// <summary>A hidden field refused a text with a control character.</summary>
    SecretControlCharacter,

    /// <summary>A hidden field holds characters such as a zero-width space.</summary>
    SecretInvisible,

    /// <summary>A hidden field could not paste.</summary>
    SecretClipboardFailed,

    /// <summary>A hidden field lost its text because it left its window.</summary>
    SecretLost,
}
