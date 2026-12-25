# qkeyhold-core

Types with no user interface and no Avalonia reference.

| Namespace | Contents |
|---|---|
| `Util.Os` | `OsTraits`: what differs by operating system, one class per system: settings folder, cursor, modifier key, file sharing, owner-only files and folders. `OsTraits.Current` is the only reader of the running system's identity |
| `Util` | `HostText`: makes untrusted text safe to show and log |
| `Config` | `SettingsLocation`: which folder holds the settings |
| `Concurrency` | `Workers`: starts, cancels and awaits every background task |
| `Logging` | `LogHub` (the logger factory), `RecentLog`, `LogFile`, `CrashLog` |
| `IO` | `AtomicFile`: replaces a file as a whole, for this account only. `SafePath`, `ConfiguredPath`: see [Paths](#paths) |
| `Security` | `SecretText`, `SecretBytes`: a password, a key or another secret that is cleared |
| `Databases` | `IDatabaseReader`, `IDatabaseWriter` and `IOpenDatabase`: reading and writing a database, whatever its format. `qkeyhold-kdbx` implements them |

## Settings folder

`SettingsLocation.Resolve` returns the first that applies:

1. The `--settings` folder.
2. The installation folder, when it holds `portable.txt`.
3. The user's folder: `%APPDATA%\QKeyhold` on Windows,
   `~/Library/Application Support/QKeyhold` on macOS, and
   `$XDG_CONFIG_HOME/qkeyhold` or `~/.config/qkeyhold` on Linux.

It creates nothing.

It throws `DirectoryNotFoundException` when the third applies and the home folder is not
a full path, and another `IOException` when `ConfiguredPath` refuses the first.

## Paths

| Origin of the text | Use | Refuses |
|---|---|---|
| A name from a database, an archive or other data | `SafePath.Child(folder, name, os)` | More than one name, `..`, a device, a stream, a name Windows would change, a link that leads out of the folder |
| A path the user wrote: settings, command line, environment | `ConfiguredPath.Resolve(value, folder, kind, os)` | An empty path, a device, a stream, a file where a folder belongs and the reverse |

What they do not protect against:

- A change after the call. Where another account can write to the folder, that account
  can put a link there before the file is opened.
- A hard link or a mount in the folder.
- A name that exists already, also in another case or Unicode form. The caller opens
  with `CreateNew` or asks the user.
- On Linux and macOS, a pipe, socket or device under a configured path passes as a
  file.
- `ConfiguredPath` accepts links and network shares, because the user chose the path.
  It expands neither `~` nor variables.

`OsTraits.IsFileName` holds the rules for names of each system.

## Files for this account only

Create every file through `OsTraits.OpenOwnerOnly` and every folder through
`CreateOwnerOnlyFolder`. Neither changes one that exists.

| System | A new file or folder |
|---|---|
| Linux, macOS | Mode 0600 or 0700 |
| Windows | An access list of its own: the account, SYSTEM and Administrators. Nothing is inherited from the folder, and a move within the drive keeps the list |

`OsTraits.StoresAccess` is false for a Windows drive that keeps no access lists,
such as FAT. Files are created there without protection; `DriveCheck` in
`qkeyhold-app` warns the user. On Linux and macOS it is always true, so such a drive
gives no warning.

## Secrets

`SecretText` holds characters and `SecretBytes` bytes in memory the garbage collector
does not move, and clears them on `Dispose`. Whoever receives one disposes it.
`DatabaseCredentials` disposes the password and the key file it holds.

Each has one owner. Use and dispose it on one thread, and hold it in a `using` while its
`Span` is in use: a dispose or the garbage collector would otherwise clear the memory
during the read, without an error. `SecretBytes.Copy` is the exception: it can meet a
dispose on another thread, and returns every byte or throws.

## Reading a database

| Result of `IDatabaseReader.Open` | Means |
|---|---|
| `Opened` | The caller disposes the database, which clears its values, and the derived key, which can write it again. `ReadOnlyReasons` is empty only when a save may write everything back |
| `OverLimit` | The file asks for a costlier key derivation than `KeyDerivationLimits` allows; it carries the cost asked for. Nothing was derived |
| `Refused` | A `DatabaseError`. `WrongKey` is certain; `WrongKeyOrDamaged` is all KDBX 3.1 can tell |

`Refused` carries `NoCredentials` when there is neither a password nor a key file.

`Open` blocks for as long as the key derivation takes: call it through `Workers`. An
`IOException` of the stream and a cancel pass through as exceptions.

## Writing a database

- `NewDatabase.DefaultHeader` holds what a new database gets unless the user chooses
  otherwise: KDBX 4.0, AES-256, compressed, Argon2id with 64 MiB, 10 passes and 2 lanes.
- `IDatabaseWriter.DeriveKey` makes a key for a new password, key file or cost, with a new
  salt.
- `Write` returns `Written`, `Refused` with a `WriteError`, or throws. Only `Written`
  means a good file; discard the target after everything else. A file system limit on the
  size of a file arrives as `ArgumentOutOfRangeException`, not as `IOException`.

## Logs

`LogHub` formats each record once: time, level, thread id, category, message,
then the exception. Untrusted text cannot imitate a record: `HostText` replaces
its unsafe characters with `_`, and each line of an exception is indented by four
spaces. A message is cut at 4,096 characters and an exception at 65,536, with `...`
at the cut.

| Destination | Levels |
|---|---|
| Standard error | `--debug`, WARN by default |
| `RecentLog`, the last 500 records, cut at 2,000 characters | INFO, or `--debug` when finer |
| `LogFile`, while open | DEBUG, or `--debug` when finer |

- `LogFile` writes `qkeyhold.log`. A second process that finds it in use writes
  `qkeyhold-<pid>.log`; opening the log deletes such files after 7 unused days.
- A file past 10 MiB moves to `<name>.1`. When Windows refuses the move because
  another program reads the file, `LogFile` keeps appending and tries again after
  another 10 MiB. A failed write closes the file.
- `CrashLog` writes the error that ends the program to
  `crash-<UTC time>-<pid>.log` and keeps the newest 10. It cleans the error's text
  as `LogHub` does and cuts it at 262,144 characters.
- Never log a password, key or token.

## Untrusted text

`HostText.Clean` treats control, format, direction, private-use and unassigned
characters, line and paragraph separators, unpaired surrogates and letters that show
nothing, such as U+3164, as unsafe. The joiners U+200C and U+200D go too, so some
scripts and emoji lose their joined look: two names could differ in them alone.
Variation selectors go for the same reason, but stay in text of several lines.

| `HostTextOptions` | Unsafe characters | Cut | For |
|---|---|---|---|
| Without `Replacement` | Removed; a tab becomes a blank, blanks at the ends go | Marked with `...` | Windows |
| With `Replacement` | Each replaced | Unmarked | The log, the console |

`Lines` keeps line ends, and with `Replacement` tabs too.
