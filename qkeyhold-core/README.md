# qkeyhold-core

Types with no user interface and no Avalonia reference.

| Namespace | Contents |
|---|---|
| `Util.Os` | `OsTraits`: what differs by operating system, one class per system: settings folder, cursor, modifier key, file sharing, owner-only files and folders. `OsTraits.Current` is the only reader of the running system's identity |
| `Util` | `HostText`: makes untrusted text safe to show and log |
| `Config` | `SettingsLocation`: which folder holds the settings |
| `Concurrency` | `Workers`: starts, cancels and awaits every background task |
| `Logging` | `LogHub` (the logger factory), `RecentLog`, `LogFile`, `CrashLog` |
| `IO` | `AtomicFile`: replaces a file as a whole, for this account only. `SteadyFile`, `FileStamp`: see [Files that others write](#files-that-others-write). `SafePath`, `ConfiguredPath`: see [Paths](#paths) |
| `Security` | `SecretText`, `SecretBytes`, `SecretCharacters`: a password, a key or another secret that is cleared |
| `Cryptography` | `IArgon2`, `IStreamCiphers` and `IStreamCipher`: the algorithms .NET does not have. `qkeyhold-crypto` implements them |
| `Databases` | `IDatabaseReader`, `IDatabaseWriter` and `IOpenDatabase`: reading and writing a database, whatever its format. `qkeyhold-kdbx` implements them. `DatabaseSession`: see [Sessions](#sessions) |
| `Storage` | `IDatabaseStore`: where databases are kept. `LocalStore` and `DatabaseBackups` keep them in files, see [Saving](#saving) |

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
  file. Open the file with `OsTraits.OpenExisting`, which refuses it at once: an
  ordinary open of a pipe waits for a writer, and no cancel ends that.
- `ConfiguredPath` accepts links and network shares, because the user chose the path.
  It expands neither `~` nor variables.

`OsTraits.IsFileName` holds the rules for names of each system.

## Files for this account only

Create every file through `OsTraits.OpenOwnerOnly` and every folder through
`CreateOwnerOnlyFolder`, which creates the missing folders above it in the same way.
Neither changes one that exists; `MakeOwnerOnly` does, for a folder with data of this
program alone.

| System | A new file or folder |
|---|---|
| Linux | Mode 0600 or 0700 |
| macOS | Mode 0600 or 0700, and no access list. One that the folder passes on is removed right after the file is created, while it is empty. Another account that opens the file before that reads what is written later |
| Windows | An access list of its own: the account, SYSTEM and Administrators. Nothing is inherited from the folder, and a move within the drive keeps the list |

`OsTraits.StoresAccess` is false for a Windows drive that keeps no access lists,
such as FAT. Files are created there without protection; `DriveCheck` in
`qkeyhold-app` warns the user. On Linux and macOS it is always true, so such a drive
gives no warning.

## Files that others write

`SteadyFile` reads a whole file that another program can write or replace meanwhile, such
as a database or a key file. It reads twice and compares content, length and time. While
they differ, or the file is held, it tries again: 20 tries, 50 ms apart, then
`FileBusyException`.

- On Linux and macOS a program that starts at that moment has a copy of the open file until
  it runs. The file of `OsTraits.OpenExisting` therefore gives up its lock before it closes.
- `CopyTo` of an open file leaves its content in the shared buffers of .NET. Read a secret
  into a `SecretBytes`.
- `ReadAsync` closes the file before it returns. `UseAsync` hands it over open, for a
  caller that writes it.
- `SteadyContent.Stamp` computes the `FileStamp`, length, time and SHA-256, from the bytes
  the caller gets.
- Not noticed: a program that pauses in the middle of its write for as long as the whole
  read takes. Check the content too.
- Both readings can come from the cache of the system. They find a change, not a fault of
  the drive.

100 MiB take 0.1 s, and 0.4 to 1.4 s with the hash, on an 8-core desktop computer of 2018
with other work; the content is in memory once. A new open for the second reading took the
same time.

## Saving

`LocalStore.SaveAsync` replaces a database in this order:

1. Follow the links, once for the whole save. Refuse a file that is read-only or a backup.
2. Write the new version to a temporary file beside it, for this account only, and flush
   it to the drive.
3. Read it back and have the caller compare it with the content in memory.
4. Take the turn of this database, which the other sessions of the program wait for. The
   lock is a file in the backup folder. The save holds it until its last file is deleted:
   another one could count on a backup that goes.
5. Compare the database with the version the new one is based on.
6. Copy it to the backups and flush the copy and its folder.
7. Give the new version the access rights of the old one.
8. Rename the temporary file to `~qkeyhold-unsaved-<16 hex digits>.tmp`, which no cleanup
   deletes. Programs that synchronize the folder ignore this name like the first one.
9. Compare again, copy the access rights again, then replace the old version by one move.
10. Flush the folder of the database.

After a move that failed, the save looks at the file and tries again while another program
holds it. From the first try on, each look compares with the old and the new version,
because a drive on the network can make a move and report a failure, or make it later:

- The new version is found: `Saved`.
- The old version is found, or no file for a new database: the new version can be deleted.
- Neither is found: the new version and the backup stay.
- "No file" counts only while the folder is the one the save started with, by device and
  number. Otherwise, as when a stick was pulled out, the save knows nothing: `Unknown`.

Every file stays unless the last look allows its deletion: the new version when the old or
the new one is under the name or no move was tried, the backup only when the old one is and
still has its length and time after that look.
A copy of the rights and a move make a look void, so a save that fails, runs out of time or
is canceled looks once more. After a tried move the result is what that look finds.

A look tries for 1 s while a program holds or changes the file, and ends 4 s after a cancel
at the latest.

A file whose content is the same and whose time is not has the same version.

A new database gets its name in step 9 by a move that fails when the name is taken: a
rename with that condition, or a link on a drive that has no such rename. A drive with
neither, such as an exFAT stick on macOS or a mounted cloud, gets an empty file first,
which the system creates only when nothing has the name. The new database then replaces
that file, after a check that it is still the same one and empty. On such a drive:

- A process killed in between, or a drive that goes away, leaves an empty file under the
  name. A new database is refused there with `Exists` until the user deletes it.
- What another program writes between the check and the rename, into the empty file or in
  its place, is lost.
- FAT on macOS can give all empty files the same number, and a mounted cloud can give a
  file another number at each question. An empty file that another program puts in the
  place of ours is then replaced too.
- When the drive also refuses a rename over an existing file, no database can be created
  or saved. The empty file is removed and the result is `Failed`.

| Result | Means |
|---|---|
| `Saved` | The new version is in place; it carries the new stamp |
| `Changed` | Another program changed, replaced or removed the file. Nothing was replaced. A backup that was made stays, and nothing is put under the name |
| `Failed` | A `SaveError`. The old version is in place, unless another program changed it since or its drive is away |
| `Unknown` | The move failed and the file could not be read afterwards, or its folder was gone. It carries the stamp of the new version, with which `LookAsync` tells later which one is in place, and `Kept`, the file of step 8, which has the new version if that is not in place |
| `KeptAside` | The move failed, and neither the old nor the new version has the name. Nothing has it, or a file that another program or the failed move put there. The new version is whole in `qkeyhold-unsaved-<16 hex digits>.kdbx`, or under the name of step 8 when the drive refuses that rename. The result names the file |
| `OperationCanceledException` | Not saved, and no move was tried or the old version is in place. After the move a cancel has no effect |

Except after `KeptAside` and `Unknown`, the old or the new version stands whole under the
name. A killed process can leave files:

- `~qkeyhold-<32 hex digits>.tmp`: a later save in the folder deletes it after a day.
- `~qkeyhold-unsaved-<16 hex digits>.tmp`, when it ends in step 9. Nothing here deletes
  this file, also not after `KeptAside` or `Unknown`: it can be the only copy.

Limits:

- Between the last comparison and the move, another program can still write, and the move
  replaces its version unseen. The backup holds the version before that.
- A program that keeps length and time is noticed only until the last reading of what it
  changed.
- Rights that are taken away between the last copy of the rights and the move come back.
- On Windows a file that another program holds open cannot be replaced. The save tries for
  2 s and returns `Held`. `OsTraits.CanBeHeld` names the errors that count.
- After a power failure right after a save, the old version can be there on Windows, which
  has no call to flush a folder, on a file system that cannot do it, and on macOS, where
  the drive can keep the names in its cache.
- With 0 backups and no usable backup folder, a save goes on without the lock. Two
  sessions of this program can then replace each other's version, as another program can.
- `Program` and the tool call `OsTraits.SurviveSizeLimit`. Without it Linux and macOS end
  the process when a file reaches the size the account may write.

What a save keeps of the old file:

| System | Kept | Lost |
|---|---|---|
| Linux | Mode, group, access list | Owner, extended attributes, other hard links |
| macOS | Mode, group, access list | Owner, extended attributes, other hard links |
| Windows | Access list, the mark "hidden", time of creation | Owner, other attributes, alternate streams, other hard links |

Linux knows the access lists of NFSv4 and SMB under other names. The new version gets the
mode only.

When the account may not give the group or the access list, only the account has rights to
the new file. A member of the old group could otherwise gain the rights of all others.

On Windows, a file that was moved into its folder keeps the rights it had before the move
until a program sets them anew. The new version gets those rights as its own, not the ones
the folder passes on.

## Backups

- Each save copies the version it replaces. `BackupSettings` holds the folder and the
  number for each database, 5 by default. With 0 there is no backup.
- The folder of a database is for the account only, also when it was found open to others.
  The same goes for the default folder of all backups, portable mode included. A folder
  the user chose keeps its rights, so others can read the names of the databases there.
- The version before a conversion from KDBX 3.1 is copied always, does not count and is
  never deleted.
- When a backup fails, nothing is saved.
- Each backup gets a later time in its name than all others, whatever the clock says, so
  after a clock that was ahead the names stay ahead.
- A file whose name has the year 9998 or a later one is no backup: it is neither listed nor
  deleted.
- An empty file is no backup, and the next save deletes it. A link is none either, and
  stays.
- When the newest backup already has the content of the old version, a save makes no other
  one. It reads the backup whole to find out, and flushes it. A conversion compares only
  with those kept for good.
- A file named like a backup of the last days of 9997 pushes the names of later backups into
  9998. Those are not listed. Delete that file.
- Every database has a folder of its own, `<name>-<16 hex digits>`. The digits are a hash
  of its full path as the system spells it, or in portable mode of the path on the same
  drive. A database that is moved or renamed starts a new folder. The old one stays.
- On Linux, a drive that ignores case (FAT, exFAT, SMB) can report the spelling that was
  typed. Two spellings then have two folders and two locks.
- A backup is an ordinary database named after its time in UTC, such as
  `20261225-143000-125.kdbx`. The name of one before a conversion ends in `-kdbx3`.
- `LocalStore.BackupFolder` and `ListBackups` find those of a database. In the folder of
  all backups, the name of the database and the times tell them apart.
- A backup opens with the password of its time.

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

- A new key, that of a new database included, is proven before the move: the file is
  opened with the password and the key file, which is read again and has to be the same.
  The key file can still change between that check and the move, which takes the time of
  the backup and up to 2 s for a held file.
- `KeyFileIsDatabase`: a KeePass database cannot become a key file, nor stay one with
  another cost. Each save gives it another content, and the key would be gone. A database
  that has one opens and is saved.
- `OverLimit`: a new database or another cost stays within `KeyDerivationLimits.Default`, the
  limits under which files open without a question. A database that has a higher cost keeps
  it when only the password or key file changes.
- A key file has at most `LongestKeyFile`, 64 MiB.
- The file read back has to have the content in memory, the cipher and compression of
  before, the cost asked for, and no lower version.
- An edit fails with `InvalidOperationException` from the start of the write to the end of
  the comparison. A later one is not in the file: `HasUnsavedChanges` stays true after
  `Saved`.
- After `Unknown` the session keeps the old and the new key. The next operation looks at
  the file first and goes on from the version it finds. While the file cannot be read, or
  its folder is not the one of then, it returns `Unknown` again and writes nothing.
  `SettleAsync` tells the user which password is valid.
- A change of key or cost during that time returns `Unsettled` with the state of the earlier
  operation. Its own password was neither checked nor used.
- After any other result but `Saved`, the session has the old key. The file of `KeptAside`
  has the new one.
- `Dispose` clears the key and the database on any thread. A save that has not finished its
  check then ends with `Refused` and `WriteError.Closed`, without another copy of the
  content; a later one ends whole. A key derivation ends early too.

## Secrets

`SecretText` holds characters and `SecretBytes` bytes in memory the garbage collector
does not move, and clears them on `Dispose`. Whoever receives one disposes it.
`SecretCharacters` is an array of the same kind for a parser or a console to fill.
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
