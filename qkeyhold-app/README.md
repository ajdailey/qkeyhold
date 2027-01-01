# qkeyhold-app

Controllers, view contracts, the command line and user-facing text. No Avalonia
reference.

| Namespace | Contents |
|---|---|
| `QKeyhold.App` | `AppServices`: the shared services |
| `Cli` | `CommandLine.Parse` and the actions it returns |
| `Browse` | What a view shows of an open database: `EntryTexts`, the rows of tree and table, `EntrySorter`, `DetailsReader`; `EntrySearch`; `EntryFields`, which reads one value for a copy or a show |
| `Command` | `CommandId`, `MenuTable`: the menus, and `Keymap`: the shortcuts, both for every platform |
| `Config` | `Settings` and `SettingsStore`: `qkeyhold.conf` |
| `Controller` | `MainController` and `HelpController`: the main window's commands; `SettingsSaver`; `DriveCheck`; `BusyWork`. For databases: `DatabasesController`, `DatabaseController`, `BrowseController`, `SearchController`, `FieldController`, `ClipboardController`, `AutoLock`, see [docs/databases.md](docs/databases.md) |
| `Log` | `EventLoopWatchdog`, and `UiActivity`, the trail of UI operations it logs |
| `View` | `IMainView`, `IUiDispatcher`, `IDatabasesView`: the tabs, and `IDatabaseView`: one tab, and `ISecretClipboard`, all implemented by `qkeyhold-ui-avalonia`; `QuestionForm`: what a question shows |
| `I18n` | `Messages.resx`, with one `UiText` constant per entry |
| `About` | Program name and version; the About dialog's content |

Commands, background work, the settings file and logs are in
[docs/help-and-logs.md](docs/help-and-logs.md).

## Shortcuts and access keys

- `Keymap` is the only place that names a key of a shortcut. `KeymapTests` fails for
  a stroke bound twice.
- `_` in a menu, button or label text marks its access key. `MenuTableTests` fails
  for a missing or repeated one.

## Rules

- Controllers hold state and decide; views render and raise events.
- Every text a user sees is an entry in `Messages.resx`. `MessagesTests` fails
  when an entry and the `UiText` constants differ.
- English is the shipped language. A translation is a `Messages.<culture>.resx`
  file beside it, chosen by the user's interface language; a missing entry falls
  back to English.
- `IUiDispatcher.Post` is the only route onto the UI thread. It names each task for
  the watchdog. Background work must not wait for a posted task.
