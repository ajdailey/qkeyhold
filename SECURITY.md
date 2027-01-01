# Security policy

## Report a vulnerability

Report a security problem privately, not in a public issue.

Leave real databases, passwords and key files out of the report. Make a new
database with invented entries if one is needed to show the problem.

1. Open the [Security tab](https://github.com/ajdailey/qkeyhold/security) of the
   repository.
2. Select **Report a vulnerability**.
3. Describe the problem, the QKeyhold version or commit, your system and the
   steps that show it.

Only the maintainer and the people added to the report can read it. The report
is published as an advisory after a fix is available.

## Supported versions

QKeyhold has no release yet. Fixes go to the `main` branch.

## Known limits

Parts of a database can stay in the memory of the computer after it was closed:

- Do not open a database on a computer you do not trust.
- Exit QKeyhold to return its memory to the system. Until that memory is used again,
  what stays in it can be read.

The code that reads and writes databases overwrites
its copies of passwords, keys and the fields of entries after use. We tested this on
Linux, with invented databases in the formats KDBX 4 and KDBX 3.1. After a database was
closed, a search of the memory found no password, no field marked as protected and no
complete key, except the one named below. This is no promise that nothing is left.
These parts can still be read:

- **Memory of the .NET runtime.** While a database opens, the runtime copies some of the
  data into memory of its own. QKeyhold overwrites the copies that we know of. Other
  copies are possible, also of titles, user names and notes. When the runtime pauses the
  program, a short piece of the data in use at that moment can stay, a password included.
- **One key of a KDBX 3.1 database.** That format stores the key for its password fields
  unencrypted in the file. QKeyhold does not clear this key from memory. In our tests, no
  password field that it could decrypt was left.
- **What was on the screen.** Titles, user names, addresses and notes that the window has
  shown can stay after a lock. Stored passwords are never shown.
- **Names.** Names of groups, fields and attachments, group notes and tags are not
  cleared at all.
- **Some key files in XML format.** If the file names another encoding than UTF-8 or is
  damaged, its text, with its key, stays in memory.
- **A database that did not open completely.** When opening is canceled or fails,
  QKeyhold spends up to one second to overwrite what it has read. If the file is
  damaged, too large for that or cannot be read to its end, up to 32 KiB of the content,
  with any passwords in it, can stay in memory.
- **Traces of the calculation.** Parts of keys, and of the numbers used to derive them,
  can stay in memory. No complete key was found in them.
- **Copies made by the system.** A swap file, a hibernation file or a crash dump
  contains what was in memory at that moment, an open database included.
- **Other programs of your account.** On most systems, a program that runs under
  your account can read the memory of your other programs. A build of QKeyhold
  that runs on the .NET runtime also accepts requests of such a program to write
  all its memory to a file.

## Audits

No person outside the project has audited the security of QKeyhold.
