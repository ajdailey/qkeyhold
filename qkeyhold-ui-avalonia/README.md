# qkeyhold-ui-avalonia

The Avalonia views: `QKeyholdApplication`, `MainWindow`, `AboutDialog`,
`TextWindow` (the log, options and licenses), `WindowBusyCursor`, and
`AvaloniaUiDispatcher`, the only class that posts to the UI thread. `Dialogs` also holds
`MessageWindow`, `CloseDialog` and `QuestionPanel`.

- A view implements a contract from `qkeyhold-app`, takes its text from
  `Messages` and does not reference a controller.
- `Platform.MenuBar` places the menus: `WindowMenuBar` in the window on Windows
  and Linux, `MacMenuBar` in the macOS menu bar, with About in the application
  menu. `OsTraits.HasApplicationMenu` chooses the class once.
- `Platform.Desktop` calls the clipboard, the file manager and the browser through
  `UiTasks`, which logs a failure and calls back. The Copy buttons of the dialogs use
  it too, as does the link in `AboutDialog`; their notice shows in the main window.
- `QuestionPanel` copies an answer from its text box to a `SecretText`. The text box
  holds a `string`, which cannot be cleared; the owner of the panel empties the box at
  once with `Clear`.
- The window looks up each key in `Keymap` before the focused control gets it;
  `KeyMapper` translates the event.
- `AltTap` gives Alt to a control that reads it itself, except for a tap of the left Alt
  key alone, which opens the menu bar. Its owner calls it from a class handler, because
  the toolkit's own access key handler listens on the window too.
- `AltTap`, `CloseDialog` and `QuestionPanel` have tests and no caller in the program
  yet.
- `QKeyholdApplication` takes a function that composes the main window, because
  a window can be created only after Avalonia has started.
- `src/icons/` holds the PNG files `tools/icons.sh` renders. `AboutDialog` shows
  the dark or light logo for the theme in use.

## Tests

Tests run on Avalonia's headless platform, with the real windows and
`MainController`. They draw with Skia, which needs an installed font.
