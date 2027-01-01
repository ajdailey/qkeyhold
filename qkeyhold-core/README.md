# qkeyhold-core

Types with no user interface and no Avalonia reference.

| Namespace | Contents |
|---|---|
| `Util.Os` | `OsTraits`: what differs by operating system, one class per system: settings folder, cursor, modifier key, input method, secure keyboard entry, clipboard marks, taking marked data back from the clipboard of Windows, a clock that goes on in a sleep, file sharing, owner-only files and folders. `LocalBus`: which addresses of a message bus are on this computer. `IDesktopWatch`: tells of the sleep and the locked session. `OsTraits.Current` is the only reader of the running system's identity |
| `Util` | `HostText`: makes untrusted text safe to show and log |
| `Config` | `SettingsLocation`: which folder holds the settings |
| `Concurrency` | `Workers`: starts, cancels and awaits every background task |
| `Logging` | `LogHub` (the logger factory), `RecentLog`, `LogFile`, `CrashLog`, `UnhandledErrors`. `FailureText`: an exception without its message, for code that handles private texts |
| `IO` | `AtomicFile`: replaces a file as a whole; `Write` for the program's files, `WriteWithFolderAccess` for what the user saves. `SteadyFile`, `FileStamp`: see [Files that others write](#files-that-others-write). `SafePath`, `ConfiguredPath`: see [Paths](#paths) |
| `Security` | `SecretText`, `SecretBytes`, `SecretCharacters`: a password, a key or another secret that is cleared |
| `Cryptography` | `IArgon2`, `IStreamCiphers` and `IStreamCipher`: the algorithms .NET does not have. `qkeyhold-crypto` implements them |
| `Databases` | `IDatabaseReader`, `IDatabaseWriter` and `IOpenDatabase`: reading and writing a database, whatever its format. `qkeyhold-kdbx` implements them. `DatabaseSession`: see [Sessions](#sessions). `DatabaseList`: see [Browsing](#browsing) |
| `Storage` | `IDatabaseStore`: where databases are kept. `IDatabasePlaces`: their places as text, for the recent files; it asks no drive. `LocalStore` implements both, and `DatabaseBackups` keeps the backups, see [Saving](#saving). `RecoveryFolder`: see [Recovery files](#recovery-files) |

## Start of a program

A program that handles passwords calls these before the first one, and before its toolkit starts:

| Call | Effect | Left |
|---|---|---|
| `UnhandledErrors.Register` | Ends the program after an error that nothing catches, without the message of the exception. Windows: before the system reports it, with the exit code `0x80131623` and no entry in the event log. Linux and macOS: `Environment.FailFast` | An error in native code does not come here |
| `OsTraits.KeepOutOfDumps` | Linux: a limit of 1 byte for core files. At 0 the kernel still hands the memory to a crash service. macOS: a limit of 0. Windows: reports of this process leave out the heap | Programs started from here inherit the limit on Linux and macOS. On Windows, after an error in native code or when a program that does not respond is closed: stacks in a report, and full dumps that the computer is set to keep |
| `OsTraits.RefuseRemoteBuses` | Linux: changes the variables with an address of D-Bus that is no socket of this computer, which the toolkit would connect to | |

The port of the .NET runtime for diagnostics stays open: only `DOTNET_EnableDiagnostics=0` in the environment at the
start closes it.

## Settings folder

`SettingsLocation.Resolve` returns the first that applies, and creates nothing:

1. The `--settings` folder.
2. The installation folder, when it holds `portable.txt`.
3. The user's folder: `%APPDATA%\QKeyhold` on Windows,
   `~/Library/Application Support/QKeyhold` on macOS, and
   `$XDG_CONFIG_HOME/qkeyhold` or `~/.config/qkeyhold` on Linux.

It throws `DirectoryNotFoundException` when the third applies and the home folder is not
a full path, and another `IOException` when `ConfiguredPath` refuses the first.

## Paths

| Origin of the text | Use | Refuses |
|---|---|---|
| A name from a database, an archive or other data | `SafePath.Child(folder, name, os)` | More than one name, `..`, a device, a stream, a name Windows would change, a link that leads out of the folder |
| A path the user wrote: settings, command line, environment | `ConfiguredPath.Resolve(value, folder, kind, os)` | An empty path, a device, a stream, a file where a folder belongs and the reverse |

The caller must do the rest:

- Open a new file with `CreateNew` or ask the user: the name can exist already.
- Open an existing file with `OsTraits.OpenExisting`, which refuses a pipe, a socket or a
  device at once. An ordinary open of a pipe waits for a writer.
- Use `SafePath` only in folders that no other account can write to. A link put there after
  the call is not noticed.

## Files for this account only

Create every file of the program through `OsTraits.OpenOwnerOnly` or `AtomicFile.Write`,
and every folder through `CreateOwnerOnlyFolder`. They leave the rights of an existing file
or folder; `MakeOwnerOnly` changes those of a folder with data of this program alone.

| System | A new file or folder |
|---|---|
| Linux | Mode 0600 or 0700 |
| macOS | Mode 0600 or 0700, and no access list |
| Windows | An access list of its own: the account, SYSTEM and Administrators |

`AtomicFile.Write` puts a new file with these rights in the place of the old one, whatever
rights that had.

`OsTraits.StoresAccess` is false for a folder on a drive that keeps no access rights, such as
FAT. Files are created there without protection; `DriveCheck` in `qkeyhold-app` warns the user.

| System | How it tells such a drive |
|---|---|
| Windows | The volume has no access lists |
| Linux | The type of the mount, unless its options close the drive to other accounts |
| macOS | The type of the mount, or its option to ignore owners |

It writes nothing, and does not ask a folder on another computer.

## Failed writes

On a full drive and at the size limit of the account, `AtomicFile` leaves the old file as it
was and throws, `LogFile` closes, and `CrashLog` returns null. .NET reports the size limit as
an `ArgumentOutOfRangeException`: a caller that writes to the stream itself must catch it
beside `IOException`.

A program that writes files calls `OsTraits.SurviveSizeLimit` at its start. Without it, Linux
and macOS end the process at that limit.

## Documents of the user

`AtomicFile.WriteWithFolderAccess` is for a file the user saves for others to read, never for
a secret. A new file gets the access its folder gives. On Linux and macOS a replaced file keeps
its permission bits. Nothing uses the method yet, and an architecture rule lists its callers.

## Files that others write

`SteadyFile` reads a whole file that another program can write or replace meanwhile, such
as a database or a key file. It reads twice and compares content, length and time, and tries
again for about a second while they differ or the file is held. Then it throws
`FileBusyException`.

- `ReadAsync` closes the file before it returns. `UseAsync` hands it over open, for a
  caller that writes it.
- `SteadyContent.Stamp` computes the `FileStamp`, length, time and SHA-256, from the bytes
  the caller gets.
- Check the content too: a program that pauses in the middle of its write is not noticed.
- Read a secret into a `SecretBytes`. `CopyTo` leaves the content in shared buffers of .NET.

## Saving

`LocalStore.SaveAsync` replaces a database in this order:

1. Follow the links. Refuse a file that is read-only or a backup.
2. Write the new version to a temporary file beside it, for this account only, and flush
   it to the drive.
3. Read it back and have the caller compare it with the content in memory
   (`IOpenDatabase.HasSameContent`).
4. Lock the database against the other sessions of this program.
5. Compare the database with the version the new one is based on.
6. Copy it to the backups.
7. Give the new version the access rights of the old one.
8. Compare again, then replace the old version by one move. A new database gets its name by a
   move that fails when the name is taken.
9. Flush the folder of the database.

While another program holds the file, the save tries the last comparison and the move again for
2 s. After a move that failed, it checks which version is in place, because a drive on the network
can make a move and report a failure. It deletes a file only if this check shows that the file is
not needed.

| Result | Means |
|---|---|
| `Saved` | The new version is in place; it carries the new stamp |
| `Changed` | Another program changed, replaced or removed the file. Nothing was replaced |
| `Failed` | A `SaveError`. This program left the old version as it was |
| `Unknown` | The move failed and the file cannot be read, as when its drive is away. It carries the stamp of the new version, with which `IDatabaseStore.LookAsync` tells later which one is in place, and `Kept`, the file with the new version if that is not in place |
| `KeptAside` | The move failed, and neither the old nor the new version has the name. The result names the file that has the new version |
| `OperationCanceledException` | Not saved. After the move a cancel has no effect |

A version that did not get its place stays in `~qkeyhold-unsaved-<16 hex digits>.tmp` or
`qkeyhold-unsaved-<16 hex digits>.kdbx`, which no cleanup deletes: it can be the only copy. See
[Unsaved versions](#unsaved-versions). Other temporary files of a killed process,
`~qkeyhold-<32 hex digits>.tmp`, are deleted by a later save after a day.

Limits:

- Another program can still write between the last comparison and the move, and the move replaces
  its version unseen. The backup holds the version before that.
- After a power failure right after a save, the old version can be there on Windows and macOS,
  and on a file system that cannot flush a folder.

What a save keeps of the old file:

| System | Kept | Lost |
|---|---|---|
| Linux, macOS | Mode, group, access list | Owner, extended attributes, other hard links |
| Windows | Access list, the mark "hidden", time of creation | Owner, other attributes, alternate streams, other hard links |

When the account may not give the group or the access list, only the account has rights to
the new file.

## Backups

- `BackupSettings` holds the folder and the number of backups for each database, 5 by
  default. With 0 there is no backup.
- When a backup fails, nothing is saved.
- The version before a conversion from KDBX 3.1 is copied always, does not count and is
  never deleted.
- When the newest backup already has the content of the old version, a save makes no
  second one.
- A backup is an ordinary database named after its time in UTC, such as
  `20261225-143000-125.kdbx`. It opens with the password of its time.
- Every database has a folder of its own, `<name>-<16 hex digits>`, for the account only. The
  digits are a hash of its path. A database that is moved or renamed starts a new folder, and
  the old one stays.
- `LocalStore.BackupFolder` and `ListBackups` find those of a database.

## Sessions

`DatabaseSession` holds an open database, its derived key and the stamp of its version. It
does not keep the password. Call it from `Workers`, one operation at a time.

| Operation | Effect |
|---|---|
| `CreateAsync` | Creates a database with a password, a key file or both, and saves it where nothing may be |
| `SaveAsync` | Replaces the version the session is based on |
| `SaveCopyAsync` | Writes a new file, where nothing may be. The session stays with its own, and its edits stay unsaved |
| `ChangeKeyAsync` | Saves with a new password, key file or both |
| `ChangeCostAsync` | Saves with another key derivation, after checking the present password and key file |
| `SettleAsync` | After `Unknown`: finds out how the operation ended that returned it first |
| `RunRecoveryAsync`, `WriteRecovery` | Write the [recovery file](#recovery-files), at each interval or once |
| `LockAsync` | Writes the recovery file, lets a running save end, and clears the key and the database |
| `DiscardAsync` | Clears the key, then removes the recovery file: the user gave the edits up. False when the file stays or its drive is away |
| `PlanMergeAsync`, `ApplyMergeAsync` | [Merge](#merging) the version another program saved |
| `LookAsync`, `WaitForChangeAsync` | Tell whether [another program changed the database](#changes-by-other-programs) |

`WriteRecovery`, `LockAsync`, `DiscardAsync`, `Dispose` and the last two may overlap with another
operation.

End of a session:

- `LockAsync`, `DiscardAsync` or `Dispose` ends it. Every edit fails from then on.
- `WaitForChangeAsync` returns null, and `LookAsync`, `UnsavedVersions.FindAsync` and `OpenAsync` throw
  `ObjectDisposedException`.
- `Dispose` clears the key and the database at once. The recovery file stays as it was written last.
- A save that has not checked its new version when the key is cleared ends with `Refused` and
  `WriteError.Closed`. A later one goes on, after a discard too, and can still put the edits into the
  database.

Opening with a key file and no password (null): `SessionKey.Open` tries the key file alone, and with an empty password only after
`WrongKey` or `WrongKeyOrDamaged`. Each try derives a key within the limits. `DatabaseSession.OpenAsync` uses it. A merge and the
opening of a recovery file try once.

Edits and saves:

- An edit fails with `InvalidOperationException` while the database is written and compared. A
  later one is not in the file: `HasUnsavedChanges` stays true after `Saved`.
- After `Unknown` the session keeps the old and the new key, and the next operation first finds out
  which version is in place. A change of key or cost returns `Unsettled` until then: its own
  password was neither checked nor used. `SettleAsync` tells the user which password is valid.
- After any other result but `Saved`, the session has the old key. The file of `KeptAside`
  has the new one.

Keys:

- A new key is proven before the move: the file is opened with the password and the key file,
  which is read again and must be the same.
- `KeyFileIsDatabase`: a KeePass database cannot become a key file, because each save changes its
  content and the key would be lost.
- `OverLimit`: a new database or another cost stays within `KeyDerivationLimits.Default`, the
  limits under which files open without a question.
- A key file has at most `LongestKeyFile`, 64 MiB.

## Recovery files

A recovery file holds the edits of one session that no saved file has. `DatabaseServices.Recovery`
turns them on; the app starts `RunRecoveryAsync` through `Workers`.

- It is an ordinary KDBX 4.1 database that opens with the password of the open one. No key
  derivation runs. An edit waits only while the database is copied in memory.
- `RecoverySettings.Default` puts it into `recovery` in the settings folder, for this account
  only, under a random name.
- The place of the database, the version the edits are based on and the time stand in one item of
  custom data, `QKeyhold.Recovery`, inside the encryption. It is taken out when the file is opened
  here; another program shows it.
- Each write replaces the file as a whole. When one fails, the earlier file stays, and the next
  interval tries again.
- In portable mode nothing is written while the drive of the program is away.

The file is removed when its edits are in a version that was read back and is in place, in a
saved copy, or were discarded. After every other result it stays. While a change of the key runs or
is `Unknown`, there is one file with each key.

| `LockResult` | Means |
|---|---|
| `Complete` | Nothing was unsaved |
| `Kept` | A recovery file has every unsaved edit, with each key that can be valid |
| `KeptInPart` | The last write failed; a file has the state of `Written`, and later edits are lost |
| `Lost` | There is no file, or its drive is away, and the unsaved edits are lost |

A lock clears the keys and the database within `RecoverySettings.LockLimit`, 4 s by default, also
when the drive does not answer or an edit does not end. At the limit the result can be `Lost` although
a save that runs still stores the edits. The password belongs to the caller, who clears it.

A session locks its file with `<id>.lock` beside it until the process ends. On a file system without
locks, such as some network folders, another process can offer the file of a running session.

## Unsaved versions

`UnsavedVersions.FindAsync` finds, right after an unlock, what belongs to the open database:
recovery files of ended sessions, and the versions a save left beside the database.

A file belongs to the database only if it opens with its derived key. A recovery file from before a
change of the password is therefore not found here: `UnsavedVersions.OpenAsync` with a password opens
one of `RecoveryFolder.FindOrphans` by itself.

`FoundVersions.Skipped` has the files that are not offered, with a reason:

| `SkipReason` | Means |
|---|---|
| `InUse` | Another process has it, an ended session still writes it, or a save is running |
| `HeldUnknown` | Another process has one with another key: of another database, or of this one before or after a change of its key |
| `OtherSession` | Another open session of this process has it or offers it. It belongs to the database |
| `TooNew` | Beside the database and dated within 5 minutes of now: a save on another computer can use it |
| `NoAccess` | The account may not read it, or not lock it |
| `Unreadable` | The drive reported a failure. Without a time, the whole folder could not be read |
| `Damaged` | It is cut or changed |
| `TooMany` | There are more files than one look reads |

- `HeldUnknown` is no failure. Show all of them in one notice, without a question.
- Await `LockAsync` before the next unlock of the same database, or its look can find the file `InUse`.

A version with the content of the database is deleted without a question. For the others the user
chooses:

| Choice | Call |
|---|---|
| Open | `OpenAsync`: a new session with the content as unsaved edits. Its save returns `Changed` if the database is not the version they were made in, and always for a file beside the database |
| Delete | `DeleteAsync`. True only when the file is known to be gone, not while its drive is away |
| Later | `Dispose`: the next unlock finds it again |

`OpenAsync` with a password takes the place of the database from the file, which anybody who knows an
earlier password can have written:

- The version the file names counts only if the key also opens the database in that place now.
  Otherwise the save returns `Changed`.
- A place on another computer is not contacted. The result is `OnNetwork` with the place, until the
  user agreed and the caller passes `usesNetwork`. `OsTraits.IsOnNetwork` says so also for a place it
  cannot judge, and on Windows and macOS for content that is only in the cloud.

## Changes by other programs

`WaitForChangeAsync` returns one of these results:

| Result | Means |
|---|---|
| `Other` | Another program changed or removed the database |
| `Unreadable` | It cannot be read any more: its drive went away, or a program holds it. Returned once |
| `Found` | It can be read again and did not change |
| null | The watch ended without a report, or the session ended |

`OsTraits.WatchHoldsDrive` selects the source of the reports:

| | Linux, macOS: `LocalWatch` | Windows, and where no watch can start: `LocalLook` |
|---|---|---|
| Source | Events of the folder | Date, size and presence of the file, every 5 s. Nothing stays open, so the drive can be ejected |
| Drive goes away or comes back | Not reported | Reported once each |
| Misses | Events on many network drives | A change that keeps date and size |

The session's own saves are not reported, and a burst of changes is reported once.

Call `LookAsync` as well when the window becomes active and before the user starts an edit. It reads
the whole file.

A drive that does not answer holds up neither a lock nor a dispose. `LocalLook` starts no other look
until the one under way is back.

## Merging

When `SaveAsync` returns `Changed` or `WaitForChangeAsync` returns `Other`, the session can merge. The
services need an `IDatabaseMerger`; the [README of the engine](../qkeyhold-kdbx/README.md#merging-two-versions)
has the rules.

1. `PlanMergeAsync` reads the file and compares it with the open database. Nothing changes, and edits go on.
2. Show `Items` and `Settings`. The texts are private and untrusted: clean each with `HostText`.
3. With `HasOtherKey`, ask which password and key file the database shall have: those of the session
   (`MergeSide.Open`) or those of the file (`MergeSide.Other`).
4. After a no, dispose the `SessionMerge`. After a yes, call `ApplyMergeAsync` with the choice.
5. Call `SaveAsync` right after when the merge came from a save. Otherwise the result is an unsaved edit.

| Result | What to do |
|---|---|
| `Planned` | Show it. `DroppedKeyChange`: tell the user that a new password or cost whose save was in doubt does not hold |
| `Unchanged` | Nothing: the file has the version of the session |
| `NeedsKey` | Ask for password and key file, and call again. They can be the ones the user knows |
| `Refused`, `NotLoaded`, `NoKeyFile`, `NotOpened` | Tell the reason |
| `Applied` | The next save replaces the version that was merged |
| `Outdated` | An edit or a third version came in between: plan again |
| `Unreadable`, `TooLarge`, `NotEnoughMemory` | Nothing changed; the plan can be applied later |

The other version stays in memory until the merge is applied or disposed, or the session ends. Any thread may
dispose it. A lock before the next save keeps the edits for the password of the file and for the chosen one.

## Secrets

`SecretText` holds characters and `SecretBytes` bytes in memory the garbage collector
does not move, and clears them on `Dispose`. Whoever receives one disposes it.
`SecretCharacters` is an array of the same kind for a parser or a console to fill.
`DatabaseCredentials` disposes the password and the key file it holds.

Each has one owner. Use and dispose it on one thread, and hold it in a `using` while its
`Span` is in use: a dispose or the garbage collector would otherwise clear the memory
during the read, without an error. `SecretBytes.Copy` is the exception: it can meet a
dispose on another thread, and returns every byte or throws.

`OsTraits.SecureKeyboard` keeps typed keys from other programs on macOS while a field for
a secret needs it. It does nothing before `Start`. Disposing the result of `Start` turns it off;
[secure keyboard entry](../qkeyhold-ui-avalonia/src/Secrets/README.md#secure-keyboard-entry)
has the details.

## Reading a database

| Result of `IDatabaseReader.Open` | Means |
|---|---|
| `Opened` | The caller disposes the database, which clears its values, and the derived key, which can write it again. `ReadOnlyReasons` is empty only when a save may write everything back |
| `OverLimit` | The file asks for a costlier key derivation than `KeyDerivationLimits` allows; it carries the cost asked for. Nothing was derived |
| `Refused` | A `DatabaseError`. `WrongKey` is certain. KDBX 3.1 cannot tell a wrong key from a damaged file: `WrongKeyOrDamaged` |

`Open` blocks for as long as the key derivation takes: call it through `Workers`. An
`IOException` of the stream and a cancel pass through as exceptions.

## Browsing

`IOpenDatabase.List` returns the groups and entries of one `Revision` as a `DatabaseList`. The list never changes, and
any thread may read it.

| Member | Gives |
|---|---|
| `Groups`, `Entries` | Flat lists, each group before those in it. The entries of a group and of its subgroups are neighbors |
| `Lists(group, entry)` | Whether a group lists an entry: its own and those of its subgroups. Only the recycle bin and its groups list what is in the bin. `GroupItem.Count` is the number |
| `Describe(entry)` | Notes, the fields by name without their values, names and sizes of attachments |
| `ReadField(field)` | The value of a password or another field for one action, as a `SecretText` the receiver disposes |

- Titles, user names, addresses and notes are `IPrivateText`: no copy, but a view of the memory of the open database. Its end
  clears them, and a later `CopyTo` throws `ObjectDisposedException`. `Length` is the most characters one can have. Copy into a buffer that you clear, and make a string only
  for what is on the screen.
- A user name, address or notes that the file marks as protected are null, and `Hidden` or `HidesNotes` says so. A title is
  always there.
- `List`, `Describe` and `ReadField` return null during an edit. The last two do so after one too: list the database again.
- Call `List` and `Describe` on a worker. An edit waits for them.

## Writing a database

- `NewDatabase.DefaultHeader` holds what a new database gets unless the user chooses
  otherwise: KDBX 4.0, AES-256, compressed, Argon2id with 64 MiB, 10 passes and 2 lanes.
- `IDatabaseWriter.DeriveKey` makes a key for a new password, key file or cost, with a new
  salt.
- `Write` returns `Written`, `Refused` with a `WriteError`, or throws. Only `Written`
  means a good file; discard the target after everything else.

## Logs

`LogHub` formats each record once: time, level, thread id, category, message,
then the exception. Untrusted text cannot imitate a record: `HostText` replaces
its unsafe characters with `_`, and each line of an exception is indented.

| Destination | Levels |
|---|---|
| Standard error | `--debug`, WARN by default |
| `RecentLog`, the last 500 records | INFO, or `--debug` when finer |
| `LogFile`, while open | DEBUG, or `--debug` when finer |

- `LogFile` writes `qkeyhold.log`, or `qkeyhold-<pid>.log` while a second process uses that
  one. It refuses a link with that name that leads out of the folder. A file past 10 MiB moves
  to `<name>.1`. A failed write closes the file.
- `CrashLog` writes the error that ends the program to
  `crash-<UTC time>-<pid>.log` and keeps the newest 10. `UnhandledErrors` calls it, and then ends the
  program through `OsTraits.EndAfterError`: .NET would print the error with its message.
- Never log a password, key or token.

## Untrusted text

Clean every text from a database, a file name or an exception with `HostText.Clean` before it
is shown; `LogHub` does so itself. Unsafe are control, format and direction characters, unpaired
surrogates and letters that show nothing. Joiners and variation selectors count as
unsafe too, because two names could differ in them alone; some scripts and emoji lose their joined
look.

| `HostTextOptions` | Unsafe characters | Cut | For |
|---|---|---|---|
| Without `Replacement` | Removed; a tab becomes a blank, blanks at the ends go | Marked with `...` | Windows |
| With `Replacement` | Each replaced | Unmarked | The log, the console |

`HostText.Mark` returns the text with a code in the place of each character that `Clean` leaves out, as in `a[U+200B]b`, and null when
there is none. Show it beside a text that has one, so that two names that look the same show how they differ.

`Lines` keeps line ends and variation selectors, and with `Replacement` tabs too.
