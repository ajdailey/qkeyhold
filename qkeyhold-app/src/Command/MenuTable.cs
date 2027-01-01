using QKeyhold.App.I18n;

namespace QKeyhold.App.Command;

/// <summary>The main window's menus, in one place for every platform.</summary>
public static class MenuTable
{
    private static readonly IReadOnlyList<MenuGroup> _menus =
    [
        new(
            UiText.MenuFile,
            [
                new MenuCommand(CommandId.Open, UiText.CommandOpen),
                new MenuCommand(CommandId.CloseTab, UiText.CommandCloseTab),
                new MenuSeparator(),
                new MenuCommand(CommandId.Lock, UiText.CommandLock),
                new MenuCommand(CommandId.LockAll, UiText.CommandLockAll),
                new MenuSeparator(),
                new MenuCommand(CommandId.Preferences, UiText.CommandPreferences),
                new MenuSeparator(),
                new MenuCommand(CommandId.Exit, UiText.CommandExit),
            ]
        ),
        new(
            UiText.MenuEntry,
            [
                new MenuCommand(CommandId.Search, UiText.CommandSearch),
                new MenuSeparator(),
                new MenuCommand(CommandId.CopyPassword, UiText.CommandCopyPassword),
                new MenuCommand(CommandId.CopyUserName, UiText.CommandCopyUserName),
                new MenuCommand(CommandId.CopyAddress, UiText.CommandCopyAddress),
                new MenuSeparator(),
                new MenuCommand(CommandId.ShowPassword, UiText.CommandShowPassword),
            ]
        ),
        new(
            UiText.MenuView,
            [
                new MenuCommand(CommandId.DetailsRight, UiText.CommandDetailsRight, MenuMark.Radio),
                new MenuCommand(CommandId.DetailsBelow, UiText.CommandDetailsBelow, MenuMark.Radio),
                new MenuSeparator(),
                new MenuCommand(CommandId.NextTab, UiText.CommandNextTab),
                new MenuCommand(CommandId.PreviousTab, UiText.CommandPreviousTab),
                new MenuSeparator(),
                new MenuGroup(
                    UiText.MenuTheme,
                    [
                        new MenuCommand(
                            CommandId.ThemeSystem,
                            UiText.CommandThemeSystem,
                            MenuMark.Radio
                        ),
                        new MenuCommand(
                            CommandId.ThemeLight,
                            UiText.CommandThemeLight,
                            MenuMark.Radio
                        ),
                        new MenuCommand(
                            CommandId.ThemeDark,
                            UiText.CommandThemeDark,
                            MenuMark.Radio
                        ),
                    ]
                ),
            ]
        ),
        new(
            UiText.MenuHelp,
            [
                new MenuCommand(CommandId.CommandLineOptions, UiText.CommandCommandLineOptions),
                new MenuSeparator(),
                new MenuCommand(CommandId.ShowLog, UiText.CommandShowLog),
                new MenuCommand(CommandId.DebugLogFile, UiText.CommandDebugLogFile, MenuMark.Check),
                new MenuCommand(CommandId.OpenLogFolder, UiText.CommandOpenLogFolder),
                new MenuCommand(CommandId.OpenSettingsFolder, UiText.CommandOpenSettingsFolder),
                new MenuSeparator(),
                new MenuCommand(CommandId.ReportIssue, UiText.CommandReportIssue),
                new MenuCommand(CommandId.CheckForUpdates, UiText.CommandCheckForUpdates),
                new MenuSeparator(),
                new MenuCommand(CommandId.About, UiText.CommandAbout),
            ]
        ),
    ];

    private static readonly HashSet<CommandId> _database =
    [
        CommandId.Open,
        CommandId.CloseTab,
        CommandId.Lock,
        CommandId.LockAll,
        CommandId.NextTab,
        CommandId.PreviousTab,
        CommandId.DetailsRight,
        CommandId.DetailsBelow,
        CommandId.Search,
        CommandId.CopyPassword,
        CommandId.CopyUserName,
        CommandId.CopyAddress,
        CommandId.ShowPassword,
    ];

    private static readonly CommandId[] _application =
    [
        CommandId.About,
        CommandId.Preferences,
        CommandId.Exit,
    ];

    /// <summary>Whether a command is for the tabs of the databases.</summary>
    /// <param name="command">The command.</param>
    public static bool IsForDatabases(CommandId command) => _database.Contains(command);

    /// <summary>Returns the menus of the menu bar.</summary>
    /// <param name="applicationMenu">
    /// True where the system has an application menu, which then holds About, Preferences and Exit; the
    /// menu bar leaves them out, and a menu left empty with them.
    /// </param>
    public static IReadOnlyList<MenuGroup> Menus(bool applicationMenu) =>
        [
            .. _menus
                .Select(menu =>
                    Trim(menu, command => !applicationMenu || !_application.Contains(command))
                )
                .Where(menu => menu.Entries.Count > 0),
        ];

    /// <summary>Leaves out commands, and with them the lines that would separate nothing.</summary>
    private static MenuGroup Trim(MenuGroup menu, Func<CommandId, bool> stays)
    {
        var entries = new List<MenuEntry>();
        foreach (var entry in menu.Entries)
        {
            var isKept = entry switch
            {
                MenuCommand command => stays(command.Command),
                MenuSeparator => entries.Count > 0 && entries[^1] is not MenuSeparator,
                _ => true,
            };
            if (isKept)
            {
                entries.Add(entry);
            }
        }
        if (entries.Count > 0 && entries[^1] is MenuSeparator)
        {
            entries.RemoveAt(entries.Count - 1);
        }
        return menu with { Entries = entries };
    }
}
