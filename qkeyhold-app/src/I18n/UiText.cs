namespace QKeyhold.App.I18n;

/// <summary>Every text a user sees; each constant names an entry in <c>Messages.resx</c>.</summary>
public enum UiText
{
    /// <summary>The File menu.</summary>
    MenuFile,

    /// <summary>The Help menu.</summary>
    MenuHelp,

    /// <summary>Ends the program, in the application menu of macOS.</summary>
    MacQuit,

    /// <summary>The Window menu of macOS.</summary>
    MacWindow,

    /// <summary>Window, Minimize, as the system names it.</summary>
    MacMinimize,

    /// <summary>Window, Zoom, as the system names it.</summary>
    MacZoom,

    /// <summary>Window, Bring All to Front, as the system names it.</summary>
    MacAllToFront,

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

    /// <summary>Lets the user choose a database.</summary>
    CommandOpen,

    /// <summary>Closes the selected tab.</summary>
    CommandCloseTab,

    /// <summary>Locks the selected database.</summary>
    CommandLock,

    /// <summary>Locks every database.</summary>
    CommandLockAll,

    /// <summary>Selects the tab on the right.</summary>
    CommandNextTab,

    /// <summary>Selects the tab on the left.</summary>
    CommandPreviousTab,

    /// <summary>Layout A.</summary>
    CommandDetailsRight,

    /// <summary>Layout B.</summary>
    CommandDetailsBelow,

    /// <summary>The heading of the recent files.</summary>
    RecentTitle,

    /// <summary>The state of a tab.</summary>
    TabLocked,

    /// <summary>The form of a file that was not open yet; 0 is its name.</summary>
    UnlockTitle,

    /// <summary>The form of a database that was locked; 0 is its name.</summary>
    LockedTitle,

    /// <summary>The folder of the file; 0 is the folder.</summary>
    UnlockFolder,

    /// <summary>The label of the password.</summary>
    UnlockPassword,

    /// <summary>The label of the key file.</summary>
    UnlockKeyFile,

    /// <summary>No key file is chosen.</summary>
    UnlockNoKeyFile,

    /// <summary>Chooses a key file.</summary>
    ButtonChooseKeyFile,

    /// <summary>Removes the chosen key file.</summary>
    ButtonRemoveKeyFile,

    /// <summary>Opens the database.</summary>
    ButtonUnlock,

    /// <summary>The database is being opened.</summary>
    UnlockWorking,

    /// <summary>The title of the file dialog for a database.</summary>
    ChooseDatabaseTitle,

    /// <summary>The title of the file dialog for a key file.</summary>
    ChooseKeyFileTitle,

    /// <summary>The files of databases, in a file dialog.</summary>
    FilesDatabase,

    /// <summary>Every file, in a file dialog.</summary>
    FilesAll,

    /// <summary>The database is not there.</summary>
    LoadMissing,

    /// <summary>The path leads to no file.</summary>
    LoadNotAFile,

    /// <summary>The file is too large; 0 is the limit.</summary>
    LoadTooLarge,

    /// <summary>Another program changes the file.</summary>
    LoadBusy,

    /// <summary>The account may not read the file.</summary>
    LoadNoAccess,

    /// <summary>The drive failed.</summary>
    LoadUnreadable,

    /// <summary>The key file cannot be read; 0 is the limit.</summary>
    OpenNoKeyFile,

    /// <summary>The password does not fit, and no key file was chosen.</summary>
    OpenWrongPassword,

    /// <summary>Password and key file do not fit.</summary>
    OpenWrongKey,

    /// <summary>The key file alone does not fit.</summary>
    OpenWrongKeyFile,

    /// <summary>KDBX 3.1: the key does not fit, or the file is damaged.</summary>
    OpenWrongKeyOrDamaged,

    /// <summary>The file is damaged.</summary>
    OpenDamaged,

    /// <summary>The content is not as the format demands.</summary>
    OpenInvalid,

    /// <summary>The file is no database.</summary>
    OpenNotADatabase,

    /// <summary>The file has the format of KeePass 1.</summary>
    OpenOlderFormat,

    /// <summary>The file needs something QKeyhold does not have.</summary>
    OpenUnsupported,

    /// <summary>The content is too large.</summary>
    OpenTooLarge,

    /// <summary>There is too little memory.</summary>
    OpenNoMemory,

    /// <summary>The key file is damaged.</summary>
    OpenDamagedKeyFile,

    /// <summary>An XML key file is too large.</summary>
    OpenKeyFileTooLarge,

    /// <summary>The password has half of a character.</summary>
    OpenHalfCharacter,

    /// <summary>An unexpected failure.</summary>
    OpenFailed,

    /// <summary>The question before an expensive opening.</summary>
    CostTitle,

    /// <summary>What it costs; 0 is the memory, 1 the passes.</summary>
    CostArgon2,

    /// <summary>What it costs; 0 is the number of rounds.</summary>
    CostAesKdf,

    /// <summary>What to do.</summary>
    CostHint,

    /// <summary>Accepts the cost.</summary>
    ButtonGoOn,

    /// <summary>The form after the user accepted the cost.</summary>
    CostAccepted,

    /// <summary>A database was locked.</summary>
    NoticeLocked,

    /// <summary>Every database was locked.</summary>
    NoticeAllLocked,

    /// <summary>A chosen file has a path that nothing can be read from.</summary>
    NoticeNotAPlace,

    /// <summary>The database cannot be changed.</summary>
    StatusReadOnly,

    /// <summary>The file is of a newer version.</summary>
    ReadOnlyNewer,

    /// <summary>A save would lose something.</summary>
    ReadOnlyUnknown,

    /// <summary>The file has a flaw.</summary>
    ReadOnlyFlawed,

    /// <summary>The number of entries in the table; 0 is the number.</summary>
    StatusEntries,

    /// <summary>One entry is in the table.</summary>
    StatusOneEntry,

    /// <summary>The heading of the tree.</summary>
    GroupsTitle,

    /// <summary>The heading of the details.</summary>
    DetailsTitle,

    /// <summary>The column of the titles.</summary>
    ColumnTitle,

    /// <summary>The column and the field of the user names.</summary>
    ColumnUserName,

    /// <summary>The column and the field of the addresses.</summary>
    ColumnAddress,

    /// <summary>The column of the last change.</summary>
    ColumnChanged,

    /// <summary>The password in the details.</summary>
    DetailsPassword,

    /// <summary>The notes in the details.</summary>
    DetailsNotes,

    /// <summary>The tags in the details.</summary>
    DetailsTags,

    /// <summary>When the entry expires.</summary>
    DetailsExpires,

    /// <summary>The attachments in the details.</summary>
    DetailsAttachments,

    /// <summary>Other fields in the details.</summary>
    DetailsFields,

    /// <summary>Tags, fields and attachments that are not shown; 0 is the number.</summary>
    DetailsMore,

    /// <summary>The mark of an expired entry or group.</summary>
    EntryExpired,

    /// <summary>The sign beside a text with characters nobody can see; 0 is the text with their codes.</summary>
    HiddenCharacters,

    /// <summary>For a screen reader, in place of eight dots.</summary>
    HiddenValue,

    /// <summary>A size; 0 is the number.</summary>
    SizeBytes,

    /// <summary>A size; 0 is the number.</summary>
    SizeKilobytes,

    /// <summary>A size; 0 is the number.</summary>
    SizeMegabytes,

    /// <summary>A size; 0 is the number.</summary>
    SizeGigabytes,

    /// <summary>The main window without an open database, beside the recent files.</summary>
    MainChoose,

    /// <summary>The system did not show the window to choose a file.</summary>
    NoticeNoFileChooser,

    /// <summary>After the user left a tab with a typed password.</summary>
    UnlockPasswordLost,

    /// <summary>For a screen reader: the row of tabs.</summary>
    TabsTitle,

    /// <summary>For a screen reader: the table.</summary>
    EntriesTitle,

    /// <summary>The table of a group without entries.</summary>
    EntriesEmpty,

    /// <summary>The details before an entry is selected.</summary>
    DetailsEmpty,

    /// <summary>For a screen reader: how deep a group is; 0 is the number, from 1.</summary>
    GroupLevel,

    /// <summary>For a screen reader: the order of a column.</summary>
    SortedUp,

    /// <summary>For a screen reader: the order of a column.</summary>
    SortedDown,

    /// <summary>For a screen reader: the divider right of the groups.</summary>
    DividerGroups,

    /// <summary>For a screen reader: the divider beside the details.</summary>
    DividerDetails,

    /// <summary>The Entry menu.</summary>
    MenuEntry,

    /// <summary>Opens the preferences.</summary>
    CommandPreferences,

    /// <summary>Goes to the field for the search.</summary>
    CommandSearch,

    /// <summary>Copies the password of the selected entry.</summary>
    CommandCopyPassword,

    /// <summary>Copies the user name of the selected entry.</summary>
    CommandCopyUserName,

    /// <summary>Copies the address of the selected entry.</summary>
    CommandCopyAddress,

    /// <summary>Shows the password of the selected entry, or hides it again.</summary>
    CommandShowPassword,

    /// <summary>The field for the search, in it while it is empty and for a screen reader.</summary>
    SearchTitle,

    /// <summary>The search covers the whole database without the recycle bin.</summary>
    SearchAllGroups,

    /// <summary>The search covers the selected group and its subgroups.</summary>
    SearchThisGroup,

    /// <summary>For a screen reader: the choice between the two above.</summary>
    SearchWhere,

    /// <summary>The search takes a regular expression in place of words.</summary>
    SearchPattern,

    /// <summary>What a search found; 0 is the number.</summary>
    SearchFound,

    /// <summary>What a search found.</summary>
    SearchOneFound,

    /// <summary>A regular expression ran into the time limit; 0 is SearchFound or SearchOneFound.</summary>
    SearchTooSlow,

    /// <summary>A regular expression has a mistake; 0 is one of the texts that start with Pattern, 1 the place.</summary>
    SearchBadPattern,

    /// <summary>An unexpected failure.</summary>
    SearchFailed,

    /// <summary>A mistake in a regular expression.</summary>
    PatternNotClosed,

    /// <summary>A mistake in a regular expression.</summary>
    PatternNotOpened,

    /// <summary>A mistake in a regular expression.</summary>
    PatternBracket,

    /// <summary>A mistake in a regular expression.</summary>
    PatternRepeat,

    /// <summary>A mistake in a regular expression.</summary>
    PatternRange,

    /// <summary>A mistake in a regular expression.</summary>
    PatternEscape,

    /// <summary>A mistake in a regular expression.</summary>
    PatternOther,

    /// <summary>Shows the value beside it.</summary>
    ButtonShow,

    /// <summary>Hides the value beside it again.</summary>
    ButtonHide,

    /// <summary>For a screen reader: the button of a field; 0 is the name of the field.</summary>
    CopyNamed,

    /// <summary>For a screen reader: the button of a field; 0 is the name of the field.</summary>
    ShowNamed,

    /// <summary>For a screen reader: the button of a field; 0 is the name of the field.</summary>
    HideNamed,

    /// <summary>For a screen reader, in place of a hidden value that shows.</summary>
    ShownValue,

    /// <summary>After a copy, in the middle of the window.</summary>
    CopiedPassword,

    /// <summary>After a copy, in the middle of the window.</summary>
    CopiedUserName,

    /// <summary>After a copy, in the middle of the window.</summary>
    CopiedAddress,

    /// <summary>After a copy, in the middle of the window.</summary>
    CopiedNotes,

    /// <summary>After a copy, in the middle of the window.</summary>
    CopiedField,

    /// <summary>After a copy, in the middle of the window.</summary>
    CopiedDate,

    /// <summary>The status bar after a copy; 0 is one of the texts that start with Copied, 1 the seconds.</summary>
    StatusCopied,

    /// <summary>The status bar after a copy without a time limit; 0 is one of the texts that start with Copied.</summary>
    StatusCopiedUntilLock,

    /// <summary>The clipboard did not take the value.</summary>
    OverlayNotCopied,

    /// <summary>A value could not be shown.</summary>
    OverlayNotRead,

    /// <summary>Nothing to copy or show.</summary>
    OverlayNoPassword,

    /// <summary>Nothing to copy or show.</summary>
    OverlayNoUserName,

    /// <summary>Nothing to copy or show.</summary>
    OverlayNoAddress,

    /// <summary>Nothing to copy or show.</summary>
    OverlayEmptyField,

    /// <summary>A value over the limit.</summary>
    OverlayTooLongToShow,

    /// <summary>A value over the limit.</summary>
    OverlayTooLongToCopy,

    /// <summary>The system did not let the program clear the clipboard.</summary>
    NoticeNotCleared,

    /// <summary>A later try has cleared it.</summary>
    NoticeClearedLater,

    /// <summary>After the automatic lock.</summary>
    NoticeLockedIdle,

    /// <summary>After the automatic lock.</summary>
    NoticeLockedSleep,

    /// <summary>After the automatic lock.</summary>
    NoticeLockedSession,

    /// <summary>The user chose a file after an automatic lock.</summary>
    NoticeChoiceDropped,

    /// <summary>The title of the dialog.</summary>
    PreferencesTitle,

    /// <summary>The label of the time until the lock.</summary>
    PreferencesIdle,

    /// <summary>A switch.</summary>
    PreferencesSleep,

    /// <summary>A switch.</summary>
    PreferencesSession,

    /// <summary>The label of the time until the clipboard is cleared.</summary>
    PreferencesClear,

    /// <summary>Under the time until the clipboard is cleared.</summary>
    PreferencesClearHint,

    /// <summary>A choice of time.</summary>
    TimeNever,

    /// <summary>A choice of time.</summary>
    TimeOneMinute,

    /// <summary>A choice of time; 0 is the number.</summary>
    TimeMinutes,

    /// <summary>A choice of time; 0 is the number.</summary>
    TimeSeconds,

    /// <summary>The same as <see cref="SearchPattern"/> where there is little room.</summary>
    SearchPatternShort,

    /// <summary>The table after a search without a result.</summary>
    EntriesNotFound,
}
