# qkeyhold-ui-avalonia

The Avalonia views: `QKeyholdApplication`, `MainWindow`, `AboutDialog`,
`TextWindow` (the log, options and licenses), `WindowBusyCursor`, and
`AvaloniaUiDispatcher`, the only class that posts to the UI thread. `Dialogs` also holds
`MessageWindow`, `CloseDialog` and `QuestionPanel`, `Databases` the tabs and what a tab
shows, and `Icons` the pictures of entries and groups.

- A view implements a contract from `qkeyhold-app`, takes its text from
  `Messages` and does not reference a controller.
- `Platform.MenuBar` places the menus: `WindowMenuBar` in the window on Windows
  and Linux, `MacMenuBar` in the macOS menu bar, with the Window menu of `MacWindowMenu`, and with About and
  Preferences in the application menu. `OsTraits.HasApplicationMenu` chooses the class once.
- `Platform.MacApplicationMenu` gives the application its menu in `Initialize`. Avalonia
  reads that menu once, before the first window, and puts its own "About Avalonia" there
  when it finds none.
- `Platform.Desktop` calls the clipboard, the file manager and the browser through
  `UiTasks`, which logs a failure and calls back. The Copy buttons of the dialogs use
  it too, as does the link in `AboutDialog`; their notice shows in the main window.
- `Platform.SecretClipboard` puts a value of a database on the clipboard, with the marks of `OsTraits.ClipboardMarks`.
  Use it for every such value, and `Desktop` for other texts only.
  On Windows `OsTraits.MarkedClipboard` takes the value back: while another program has the clipboard open, the toolkit
  takes its own data for foreign and forgets it.
- `Platform.DesktopWatch` chooses the class that follows sleep and session, see [Sleep and session](#sleep-and-session).
- `Platform.MinimizedPicture` keeps the content of every window out of the previews of the system: a minimized window
  draws nothing, and the system would go on to show its last picture. It follows each window that opens, so a new kind of
  window needs nothing. One that hides something when it is minimized implements `IMinimizedWindow`.

  | System | Class | What shows |
  |---|---|---|
  | Windows | `WindowsMinimizedPicture` | The icon on a plain ground. The system asks the window for each preview, minimized or not |
  | macOS | `MacMinimizedPicture` | The icon, as the picture of the window in the Dock |
  | Linux | None | What the desktop keeps |

  On all systems the main window hides a shown password once it is minimized, and on Windows before.
- `Dialogs.Modal.Open` opens every window that blocks its owner, without a Minimize button.
- `MainWindow.HideShown` hides every value that shows. Each window opened with `Modal.Open`, each `QuestionPanel` and
  `FileChooser` call it before they show, so a new dialog needs nothing. Choose files through `FileChooser` only.
- `InputWatch` tells the main window of each key and each use of the mouse in all its windows. A move counts when the
  pointer is on another place of the screen: the systems also send one when a window opens under it. Register it before
  every other class handler for input.
- `QuestionPanel` has a `SecretField` for each label of a `QuestionForm`, and is their owner: an
  answer waits for a running paste, and no text stays in a field after an answer, `Clear` or a
  failure. The receiver disposes the answers; the panel does when the receiver throws. A lock
  calls `Clear` before it removes the panel. A field that lost its text has to be filled in again.
- `Secrets` holds `SecretField`, the control for typing and showing a secret, with a
  [README of its own](src/Secrets/README.md). `QuestionPanel` uses it.
- The window looks up each key in `Keymap` before the focused control gets it;
  `KeyMapper` translates the event. The shortcut of a disabled menu item does nothing.
- `HeldKey` tells the repeats of a held key from its press, which the toolkit does not. `DatabasesView` lets Enter, Escape
  and Space on a button count once, also for a question over a tab.
- `MenuKeys` gives all keys to an open menu. Register it after `HeldKey` and before every other class handler for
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
| `SearchBar` | The field for the search and its result |
| `DetailsPane` | The details of the selected entry, a `FieldRow` for each field. `ShownSecret` shows a hidden value |
| `CopyOverlay` | The message over the window after a copy |

- `RowPanel` has lines for the rows on the screen only, and asks `IRows` for a row when its line comes onto
  the screen. All lines have the same height, which follows the size of the text.
- A lock calls `Clear`, which takes the text out of each line, tooltip and detail before it removes them. The toolkit
  or a screen reader can hold a removed control for a while. Put a text of a database only into a control that `Clear` reaches.
- The names for a screen reader are made when it asks, and nothing keeps them.
- The details have no text to select: a copy goes through `SecretClipboard`, which clears it later.
- `LazyStack` makes the rows of a long list of fields when they come near the screen, `ShownSecret` its lines.
- A text can need seconds, when each of its characters is in another font or in none. Ask `TextTurn.HasTime` before a
  text of a database is laid out: after 10 ms it says no, and measures the control again in a later turn. A lock comes in
  between. `FittedText` bounds the work for one text, and `FontFaces` remembers where a character is.
- The keyboard focus is on the line of the selected row, and on the panel while that row is not on the screen.
- `NotesView` lays out the parts of long notes near the screen only. A part with too many pieces gives its rest to a new
  part, so nothing is left out. `CutDirection` keeps the order of text from right to left at such a cut.
- A `TextCell` that is too narrow shows `...` at the end of its text, and at the start for a text with `ShownText.KeepsEnd`:
  the end of a computer's name tells whose it is.
- Colors are resources of the theme, in `Databases/Styles.axaml`.
- `Theme.AccentColors` makes links, and texts on the accent color of the desktop, readable at 4.5 to 1 in both themes. Use
  `AccentTextBrush` for a text or line in that color, and never `SystemAccentColor`, which can be any color.

## Copies of a copied value

`SecretClipboard` also takes back what the mouse has selected in a search, which the toolkit puts on a clipboard of its own on X11.

`SecretTransfer` holds the value in a `SecretText`, which a clearing, the next copy and the exit clear. The toolkit takes a
text for the clipboard as a string only, so these copies stay until the garbage collector or the system reuses the memory:

| Copy | Made | Cleared |
|---|---|---|
| A string | For each paste on Windows and Linux; once at the copy on macOS | No |
| The text as bytes, in the toolkit | The same | No |
| The memory of the system's clipboard | The same; on Linux the X server has it only during a paste | With the clipboard, without overwriting |
| What another program has pasted | By that program | No |

`WindowMemoryTests` finds nothing of a value that was shown or copied and not pasted.

| System | Marks |
|---|---|
| Windows | `ExcludeClipboardContentFromMonitorProcessing`, `CanIncludeInClipboardHistory` and `CanUploadToCloudClipboard` |
| macOS | `org.nspasteboard.ConcealedType`, a convention of clipboard programs |
| Linux | `x-kde-passwordManagerHint`, which Klipper and some other programs follow |

## Sleep and session

| Class | Source | The sleep waits |
|---|---|---|
| `WindowsDesktopWatch` | Messages about power and session to the main window | For the window to be cleared |
| `MacDesktopWatch` | Notifications of the workspace, and `com.apple.screenIsLocked` | For the window to be cleared |
| `LinuxDesktopWatch` | logind, and the signal `ActiveChanged` of the screen saver, over D-Bus | For window and memory, up to the limit of logind |

- `LinuxDesktopWatch` uses `Tmds.DBus.Protocol`, which Avalonia brings, and connects to buses with a `unix:` address only.
  The sleep, the session and the screen saver have a connection each, so a try for one that is missing leaves the others
  alone. Each call gets 5 seconds, and an answer of a wrong type counts as none. After a loss, and while a part is
  missing, `LinuxBus` tries again after 1 second, then after growing times up to a minute.
- What a system does not tell is logged once as a warning, and its return once.
- On Windows the main window is drawn before the call returns. macOS draws it after.

## Tests

Tests run on Avalonia's headless platform, with the real windows and
`MainController`. They draw with Skia, which needs an installed font.
`DesktopWatchTests` start a `dbus-daemon` of their own and are skipped without one.
No test uses the clipboard or the session of the account. `SecretMemoryTests` and `WindowMemoryTests` need Linux, which shows a program its own
memory and that of its child.
