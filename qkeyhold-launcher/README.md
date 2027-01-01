# qkeyhold-launcher

The `qkeyhold` program: `Program` parses the command line and returns the
exit status.

| Status | Meaning |
|---|---|
| 0 | Success, `--help` and `--version` included |
| 2 | A command line QKeyhold does not accept |
| 3 | The account has no home folder, or its path is not a full one, or `--settings` names no usable folder. The message goes to standard error, then to a window where one can open. On Linux also: the X display is missing or does not answer; the message goes to standard error |
| 4 | The system asked the program to end and the window did not close within 3 s |

`Gui` creates the services, runs the window and closes the services. The UI loop runs between
the start and the end of `OsTraits.SecureKeyboard`; a failure of it is a warning in the log.
Before the toolkit starts, `Gui` keeps the memory out of dumps and refuses message buses on another computer.
`UiFailures` logs an exception that escapes an event on the UI thread and lets
the program go on, unless more than 10 come within 1 s. An error that ends the
program is written to a crash file in the log folder. Both have type, number and place of the exception, but not its
message, which can quote a text of a database. A missing display writes no
crash file; the debug log has the toolkit's error.

`Databases.Compose` connects `qkeyhold-crypto`, `qkeyhold-kdbx` and `LocalStore` to a view of
the databases, for `MainController`.

`ShutdownHook` handles SIGTERM, SIGINT and SIGHUP, and on Windows a closed
console and a shutdown. It closes the window without a question, so running saves
finish and the log closes; `Workers` waits at most 5 s for them. SIGKILL, a
Windows Task Manager end and a power loss run nothing, so a save replaces its
file as a whole. A signal before the window exists ends the program at once.

`--help`, `--version` and an error open no window and do not start Avalonia.

## Tests

This module references every other one, so its tests also hold the
[architecture rules](docs/architecture-rules.md) and the list of background tasks.
