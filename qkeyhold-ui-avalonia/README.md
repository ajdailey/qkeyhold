# qkeyhold-ui-avalonia

The Avalonia views: `QKeyholdApplication`, `MainWindow`, `AboutDialog`,
`TextWindow` (the log, options and licenses), `WindowBusyCursor`, and
`AvaloniaUiDispatcher`, the only class that posts to the UI thread. `Dialogs` also holds
`MessageWindow`, `CloseDialog` and `QuestionPanel`, `Databases` the tabs and what a tab
shows, and `Icons` the pictures of entries and groups.

- A view implements a contract from `qkeyhold-app`, takes its text from
  `Messages` and does not reference a controller.
- `Platform.MenuBar` places the menus: `WindowMenuBar` in the window on Windows
  and Linux, `MacMenuBar` in the macOS menu bar, with About in the application
  menu. `OsTraits.HasApplicationMenu` chooses the class once.
- `Platform.Desktop` calls the clipboard, the file manager and the browser through
  `UiTasks`, which logs a failure and calls back. The Copy buttons of the dialogs use
  it too, as does the link in `AboutDialog`; their notice shows in the main window.
- `QuestionPanel` has a `SecretField` for each label of a `QuestionForm`, and is their owner: an
  answer waits for a running paste, and no text stays in a field after an answer, `Clear` or a
  failure. The receiver disposes the answers; the panel does when the receiver throws. A lock
  calls `Clear` before it removes the panel. A field that lost its text has to be filled in again.
- `Secrets` holds `SecretField`, the control for typing and showing a secret, with a
  [README of its own](src/Secrets/README.md). `QuestionPanel` uses it.
- The window looks up each key in `Keymap` before the focused control gets it;
  `KeyMapper` translates the event. The shortcut of a disabled menu item does nothing.
- `MenuKeys` gives all keys to an open menu. Register it before every other class handler for
  keys, or shortcuts run behind the menu.
- `AltTap` gives Alt to a control that reads it itself, except for a tap of the left Alt
  key alone, which opens the menu bar. Its owner calls it from a class handler.
- `AltTap` and `CloseDialog` have tests and no caller in the program.
- `QKeyholdApplication` takes a function that composes the main window, because
  a window can be created only after Avalonia has started.
- `src/icons/` holds the PNG files `tools/icons.sh` renders. `AboutDialog` shows
  the dark or light logo for the theme in use.

## Databases

| Class | Task |
|---|---|
| `DatabasesView` | `IDatabasesView`: tabs, recent files, and which tab is in the window |
| `DatabaseTab` | `IDatabaseView`: the form, the open database, a question over both |
| `UnlockPane` | The form, with the field for the password |
| `BrowsePanes` | Places groups, entries and details, and the dividers between them |
| `GroupTree`, `EntryList` | The rows, each a `RowPanel` in a scroll viewer |
| `DetailsPane` | The details of the selected entry |

- `RowPanel` has lines for the rows on the screen only, and asks `IRows` for a row when its line comes onto
  the screen. All lines have the same height, which follows the size of the text.
- A lock calls `Clear`, which takes the text out of each line, tooltip and detail before it removes them. The toolkit
  or a screen reader can hold a removed control for a while. Put a text of a database only into a control that `Clear` reaches.
- The names for a screen reader are made when it asks, and nothing keeps them.
- The details have no text to select: the clipboard would keep a copy that nothing clears.
- The keyboard focus is on the line of the selected row, and on the panel while that row is not on the screen.
- `NotesView` lays out the parts of long notes near the screen only.
- Colors are resources of the theme, in `Databases/Styles.axaml`.

## Tests

Tests run on Avalonia's headless platform, with the real windows and
`MainController`. They draw with Skia, which needs an installed font.
`SecretMemoryTests` and `WindowMemoryTests` need Linux, which shows a program its own
memory and that of its child.
