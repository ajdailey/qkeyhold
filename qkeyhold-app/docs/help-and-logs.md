# Commands, Help and logs

The menu commands, background work, settings file and logs in
[qkeyhold-app](../README.md).

## Commands and menus

`MenuTable` lists every menu once. `IMainView.CommandChosen` reports a choice,
and `MainController` runs it, passing the Help commands to `HelpController`.
`MenuTable.Menus(applicationMenu: true)` leaves out About and Exit, which macOS
has in its application menu, and with them the empty File menu.

| Command | Behavior |
|---|---|
| Theme | Applies at once and saves `ui.theme` on a worker |
| Exit | Closes the window with `IMainView.CloseNow`, as `ShutdownHook` does |
| Show Log | Shows `RecentLog` and clears the warning marker |
| Debug Log File | Opens or closes `LogFile` on a worker and saves `log.file`. The mark shows whether the file is open, so it stays clear after a failure |
| Open Log Folder, Open Settings Folder | Creates the folder on a worker, then opens it |
| Report an Issue | Copies `AboutInfo.Details` and opens the issue page |
| Check for Updates | Opens the release page. QKeyhold makes no connection itself |
| About | Reads `LICENSE` and `NOTICE` on a worker, then shows `AboutInfo` |

A result that arrives after the window has closed is dropped.

## Background work

- `Workers` (`qkeyhold-core`) starts every background task, logs its failure and
  cancels all of them at exit. Clipboard and workers together get at most 5 s.
- `BusyWork` is for work the user waits for. It raises the window's
  `BusyCounter`, runs the work, handles the result on the UI thread and lowers the
  counter, also when the work or the handler throws. The busy cursor shows while
  the counter is above 0.
- `BusyWork.StartTask` does the same for work that waits, for example for a file.
- Upkeep the user does not wait for, such as saving the theme, uses
  `Workers.TryStart` and shows no busy cursor.
- `BusyCoverageTests` in the launcher's tests lists every place that starts a task
  and what the user sees meanwhile.
- `UiTasks` (`qkeyhold-ui-avalonia`) starts the toolkit's tasks that belong to the UI
  thread, such as the clipboard's. It logs a failure and calls back; a notice tells the
  user when Copy fails.

## UI thread watchdog

`EventLoopWatchdog` posts a probe to the UI thread every 250 ms. A probe that has
not run after 100 ms logs a warning with the trail of UI operations, then the
whole delay once it runs.

- `UiActivity` keeps the trail: the operations in progress, outermost first, and
  the last 8 names finished. An operation is a chosen command, a posted task or a call
  of the clipboard.
- `in the toolkit` means that no QKeyhold operation is in progress: the time goes
  to layout, painting or the system. A computer under load reports such stalls too.
- The launcher starts it once the first window has opened, when debug logging is
  on at start (`-d debug`, `--log` or `log.file`). Help > Debug Log File does not start it later.

## Settings file

`SettingsStore` reads and writes `qkeyhold.conf`: `key=value` lines with
`version=1`.

| Key | Values | Default |
|---|---|---|
| `ui.theme` | `system`, `light`, `dark` | `system` |
| `log.file` | `true`, `false` | `false` |
| `layout.details` | `right`, `below` | `right` |
| `layout.groups-width`, `layout.details-width`, `layout.details-height`, `layout.user-name-width`, `layout.address-width`, `layout.changed-width` | 40 to 4000 | 216, 344, 264, 116, 191, 95 |
| `lock.idle-minutes` | 0 to 1440; 0 is never | 10 |
| `lock.on-sleep`, `lock.with-session` | `true`, `false` | `true` |
| `clipboard.clear-seconds` | 0 to 3600; 0 is only at a lock or the exit | 15 |
| `recent.1` to `recent.10` | The full path of a database, the newest first. `%` and four hexadecimal digits stand for `%`, a control character and a blank at an end | None |

`Load` and `Update` handle a bad file as follows:

| Case | Result |
|---|---|
| Missing file | Defaults; the first change creates it |
| Unknown value | That key's default, with a warning |
| Unknown key | Kept at the next save |
| Unreadable file, a line without `=`, another version, or over 1 MiB | Defaults, with a warning; the next save first renames it to `qkeyhold.conf.invalid` |
| Failed save | A warning and a notice; the change applies until exit |

`DriveCheck` checks once at the start whether the drive of the settings folder stores
access rights, by `OsTraits.StoresAccess`. If not, it shows a notice and logs a warning.

`SettingsSaver` saves a change of the view on a worker, in order, and combines
the changes that wait. An unexpected exception is logged and shown like a failed
save, and later changes are still saved.

`Update` applies changes one after another under a lock, so two concurrent
changes keep both.
