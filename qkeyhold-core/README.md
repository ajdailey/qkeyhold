# qkeyhold-core

Types with no user interface and no Avalonia reference.

| Namespace | Contents |
|---|---|
| `Util.Os` | `OsTraits`: what differs by operating system, one class per system: settings folder, cursor, modifier key, file sharing, owner-only files and folders. `OsTraits.Current` is the only reader of the running system's identity |
| `Util` | `HostText`: makes untrusted text safe to show and log |
| `Config` | `SettingsLocation`: which folder holds the settings |
| `Concurrency` | `Workers`: starts, cancels and awaits every background task |
| `Logging` | `LogHub` (the logger factory), `RecentLog`, `LogFile`, `CrashLog` |
| `IO` | `AtomicFile`: replaces a file as a whole; `Write` for the program's files, `WriteWithFolderAccess` for what the user saves. `SteadyFile`, `FileStamp`: see [Files that others write](#files-that-others-write). `SafePath`, `ConfiguredPath`: see [Paths](#paths) |
| `Security` | `SecretText`, `SecretBytes`, `SecretCharacters`: a password, a key or another secret that is cleared |
| `Cryptography` | `IArgon2`, `IStreamCiphers` and `IStreamCipher`: the algorithms .NET does not have. `qkeyhold-crypto` implements them |
| `Databases` | `IDatabaseReader`, `IDatabaseWriter` and `IOpenDatabase`: reading and writing a database, whatever its format. `qkeyhold-kdbx` implements them. `DatabaseSession`: see [Sessions](#sessions) |
| `Storage` | `IDatabaseStore`: where databases are kept. `LocalStore` and `DatabaseBackups` keep them in files, see [Saving](#saving). `RecoveryFolder`: see [Recovery files](#recovery-files) |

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
  `RequireRegularFile` checks a file opened in another way. `NotAFileException.IsNullDevice`
  tells `/dev/null` and `NUL` from the others.
- `ConfiguredPath` accepts links and network shares, because the user chose the path.
  It expands neither `~` nor variables.

`OsTraits.IsFileName` holds the rules for names of each system.

## Files for this account only

Create every file of the program through `OsTraits.OpenOwnerOnly` or `AtomicFile.Write`,
and every folder through `CreateOwnerOnlyFolder`, which creates the missing folders above
it in the same way. `OpenOwnerOnly` and `CreateOwnerOnlyFolder` do not change one that
exists; `MakeOwnerOnly` does, for a folder with data of this program alone.

| System | A new file or folder |
|---|---|
| Linux | Mode 0600 or 0700 |
| macOS | Mode 0600 or 0700, and no access list. One that the folder passes on is removed right after the file is created, while it is empty. Another account that opens the file before that reads what is written later |
| Windows | An access list of its own: the account, SYSTEM and Administrators. Nothing is inherited from the folder, and a move within the drive keeps the list |

`AtomicFile.Write` replaces a file by a new one:

| System | The new file |
|---|---|
| Linux, macOS | Mode 0600, also when the old one had another |
| Windows | An access list for this account as above, also when the old one let others read. The mark "hidden" stays |

`OsTraits.StoresAccess` is false for a Windows drive that keeps no access lists,
such as FAT. Files are created there without protection; `DriveCheck` in
`qkeyhold-app` warns the user. On Linux and macOS it is always true, so such a drive
gives no warning.

## Failed writes

On a full drive and at the size limit of the account (`ulimit -f`), `AtomicFile` leaves the
old file as it was and throws, `LogFile` closes, and `CrashLog` returns null. `AtomicFile`
throws an `IOException`, with one exception: .NET reports the size limit as an
`ArgumentOutOfRangeException`, which reaches a caller that writes to the stream itself.

## Documents of the user

`AtomicFile.WriteWithFolderAccess` is for a file the user saves for others to read, never for
a secret. Nothing uses it yet, and an architecture rule lists its callers.

| System | New file | File it replaces |
|---|---|---|
| Linux, macOS | The umask and the folder's default list decide | Keeps its read, write and execute bits, set before the content is written. Owner, group, access lists and the set-user and set-group bits are not kept |
| Windows | The folder's inherited access list | The same: a list of its own goes |

A link is replaced itself and counts as a new file.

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
- `~qkeyhold-unsaved-<16 hex digits>.tmp`, when it ends in step 9. It can be the only copy, so
  no age limit applies to it. See [Unsaved versions](#unsaved-versions).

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
| `RunRecoveryAsync`, `WriteRecovery` | Write the [recovery file](#recovery-files), at each interval or once |
| `LockAsync` | Writes the recovery file, lets a running save end, and clears the key and the database |
| `DiscardAsync` | Clears the key, then removes the recovery file: the user gave the edits up. False when the file stays or its drive is away |
| `LookAsync`, `WaitForChangeAsync` | Tell whether [another program changed the database](#changes-by-other-programs) |

`WriteRecovery`, `LockAsync`, `DiscardAsync`, `Dispose` and the last two may overlap with another
operation.

A session ends once:

- A second `LockAsync` returns the result of the first, and a `Dispose` during a lock leaves the
  end to the lock. After a `Dispose` or `DiscardAsync`, both others throw or do nothing.
- From the start of a lock every edit fails with `InvalidOperationException`.
- `LookAsync`, `UnsavedVersions.FindAsync` and `OpenAsync` throw `ObjectDisposedException` when the
  session ends during them, and hand out nothing.
- What the caller does after an `await` never runs inside a lock, a dispose or a discard.
- A save whose new version was already checked goes on after each end, a discard included, and can still
  put the edits into the database.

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
  content; a later one ends whole. A key derivation ends early too. The recovery file stays
  as it was written last.
- After an `Unknown` that never settles, such as a drive that came back under another number
  and without the file, `SaveCopyAsync` still works.

## Recovery files

A recovery file holds the edits of one session that no saved file has. `DatabaseServices.Recovery`
turns them on; the app starts `RunRecoveryAsync` through `Workers`.

- It is an ordinary KDBX 4.1 database with the password, salt and cost of the open one. No key
  derivation runs. Everything else random is new with each write.
- `RecoverySettings.Default` puts it into `recovery` in the settings folder, for this account
  only. In portable mode that is the program's folder.
- Its name is random. The place of the database, the version the edits are based on and the time
  stand in one item of custom data, `QKeyhold.Recovery`, inside the encryption. It is taken out
  when the file is opened here; another program shows it.
- An edit waits only while the database is copied in memory.
- Each write replaces the file as a whole. When one fails, the earlier file stays, and the next
  interval tries again. When a program holds the earlier file or has written into its place, the new one
  gets another name.
- A file counts as the one written last while it has the same number, length and time. The time may differ
  by 2 s, as FAT rounds it. On a drive without numbers only length and time count. A foreign file of the
  same length and time that was written in place is not noticed.
- The folder is created with the first edit. In portable mode nothing is written while `portable.txt` is not
  beside it: a stick that was pulled out can leave its mount point on the computer. The result is `Failed`
  until the stick is back.
- `NotNeeded` means that the file has the present edits, key and version, and that the drive still
  has it as it was written. Otherwise it is written again.

The file is removed when its edits are in a version that was read back and is in place, in a
saved copy, or were discarded. After `KeptAside`, `Unknown`, `Changed`, `Failed` and a cancel it
stays, also when an edit followed the write of a save that succeeded.

While a change of the key runs or is `Unknown`, each write makes two files, one with each key. After
the change the file is written with the new key before the operation returns, and the other one goes. If
that write fails, the one with the old key stays until the next interval.

A file written during a save or a change of the key names the version from before. When a lock reaches its
limit or the program is killed at that moment, the edits are found, `IsBasedOnPresent` is false, and the
save of the recovered session returns `Changed` although only this program changed the database.

After a change of the key that was running or `Unknown` at a lock, two files stay, and the next unlock finds
only the one with its password. The other one is neither found nor reported by `FindAsync`. After a change
that succeeded it still opens with the old password and has the edits up to that lock.
`RecoveryFolder.FindOrphans` lists it.

| `LockResult` | Means |
|---|---|
| `Complete` | Nothing was unsaved |
| `Kept` | A recovery file has every unsaved edit, with each key that can be valid |
| `KeptInPart` | The last write failed; a file has the state of `Written`, and later edits are lost |
| `Lost` | There is no file, or its drive is away, and the unsaved edits are lost |

The result is taken from the drive at the end of the lock. At the limit it can be `Lost` although a save
that runs still stores the edits.

A lock clears within `RecoverySettings.LockLimit`, 4 s by default, also when the drive does not answer or
an edit does not end:

- the key, and the new one of a change that runs
- the content of the key file of that change; the password belongs to the caller
- the database, and each version that `FindAsync` or `OpenAsync` has open

A write that hangs in the drive then still has the keys of that one file, until the drive answers. They
open no other file. `Dispose` and `DiscardAsync` clear the same at once.

A session holds `<id>.lock` beside its file, open for itself alone. The system ends that hold with
the process, however it ends. `RecoveryFolder.FindOrphans` lists the files that no session of this
process has; one of another process shows when it is taken. Within a process this needs no locks.

Between processes the hold has no effect in these cases:

- On a file system without locks, such as some network folders.
- In a portable folder that a program synchronizes between two computers.
- After somebody deleted the lock file.

Another process can then offer the file of a running session, and delete it once its edits are
saved or refused there. The running session writes its edits again with its next write or lock.
They are lost only if it is killed before. If both processes write in the same moment, one of the
two files is lost.

## Unsaved versions

`UnsavedVersions.FindAsync` finds, right after an unlock, what belongs to the open database:

- Recovery files of ended sessions.
- `~qkeyhold-unsaved-*.tmp` and `qkeyhold-unsaved-*.kdbx` beside the database, which a save left.
  An empty one and a link are left out. The look takes the turn of the database first.

A file belongs to the database only if it opens with its derived key. Another one stays and is not
reported, unless another process has it (`HeldUnknown`). A recovery file of a database whose salt has changed
since, as by a change of the password or a save in some programs, is therefore not found here:
`UnsavedVersions.OpenAsync` with a password opens one of `RecoveryFolder.FindOrphans` by itself.

`FoundVersions.Skipped` has the files that are not offered, with a reason:

| `SkipReason` | Means |
|---|---|
| `InUse` | Another process has it, a session of this process that has ended still writes it, or a save has the turn of the database, still after 1 s |
| `HeldUnknown` | Another process has one with another key: of another database, or of this one before or after a change of its key |
| `OtherSession` | Another session of this process that has not ended has it or offers it. It belongs to the database: its start has the key of the session |
| `TooNew` | Beside the database and dated within 5 minutes of now: a save on another computer can use it |
| `NoAccess` | The account may not read it, or not lock it |
| `Unreadable` | The drive reported a failure. Without a time, the whole folder could not be read, is a file, or is away with a portable program. A folder that is only missing is not told |
| `Damaged` | It is cut or changed. A damaged start does not tell which database it belongs to |
| `TooMany` | One look reads at most 200 starts, and 50 files and 1 GiB whole. Files of other sessions of this process do not count |

- `HeldUnknown` is information and no failure. Join all of them into one quiet note without a question.
- The start of a file is read first. Only one with the key of the session is read whole.
- One session of the process looks through a folder at a time and locks one file at a time, so that two
  unlocks do not hide each other's files.
- When a file goes during the look, the folder is listed again, up to 10 times: its session
  can have written another one.
- The end of a session gives back what it still offers. Await `LockAsync` before the next unlock of the same
  database, or its look can find the file `InUse`.
- The file that the session has open is never judged, also under another path or a link. Nor are
  its own recovery files and the versions it still offers.
- A file of another session is only looked at. Its edits show once they are in a recovery file:
  up to `RecoverySettings.Interval` after the first one.

A version with the content of the database is deleted without a question, after a last look that
the database still has that content. The session must have no edits, and the drive must be able to
tell the file from the open one. For the others the user chooses:

| Choice | Call |
|---|---|
| Open | `OpenAsync`: a new session with the content as unsaved edits. Its save returns `Changed` if the database is not the version they were made in, and always for a file beside the database |
| Delete | `DeleteAsync`. True only when the file is known to be gone, not while its drive is away |
| Later | `Dispose`: the next unlock finds it again |

A session deletes what its own saves left beside the database once a later save is in place and
nothing changed the file.

`OpenAsync` with a password takes the place of the database from the file. Anybody who knows a
password of then can have written it, so:

- The version counts only if the key also opens the database in that place now. Otherwise the save
  returns `Changed`, as it does when the item of custom data is gone or names a place of another
  system.
- A place on another computer is not contacted. The result is `OnNetwork` with the place, until the
  user agreed and the caller passes `usesNetwork`. `OsTraits.IsOnNetwork` tells which place that is, see below.
- The place in a file beside the database is ignored.

`OsTraits.IsOnNetwork` follows links without contacting the place. It says "on another computer" also for a place
it cannot judge, and on Windows and macOS for content that is only in the cloud.

A recovery file that the user opens as a database, with `DatabaseSession.OpenAsync`, loses the item,
and its save writes to the file itself.

## Changes by other programs

`WaitForChangeAsync` returns when there is news of the database:

| Result | Means |
|---|---|
| `Other` | Another program changed or removed it |
| `Unreadable` | It cannot be read any more: its drive went away, or a program holds it. Told once |
| `Found` | It can be read again and did not change |
| null | The watch ended without a report, or the session ended |

`OsTraits.WatchHoldsDrive` selects the source of the reports:

| | Linux, macOS: `LocalWatch` | Windows, and where no watch can start: `LocalLook` |
|---|---|---|
| Source | Events of the folder | Date, size and presence of the file, every 5 s, with links followed anew |
| Between two reports | The system watches the folder | Nothing is open, so the drive can be ejected. A watched folder would hold it |
| Drive goes away or comes back | Not reported. `LookAsync` returns `Unreadable` and a save fails while it is away. Each `LookAsync` ends the watch, and a wait goes on with a new one | Reported once each |
| Misses | Events on many network drives | A change that keeps date and size |

The session compares versions after each report, so its own saves are no news. A burst of changes
is one report: it ends after 0.5 s of rest or after 5 s.

Call `LookAsync` as well when the window becomes active and before an edit is saved. It reads the
whole file. A save compares the content in any case.

After `LookAsync` the next wait compares once more, for what changed between the two watches.

A drive that does not answer holds up neither a lock nor a dispose. `LocalLook` starts no other look
until the one under way is back.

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
