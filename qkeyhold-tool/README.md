# qkeyhold-tool

A command-line tool for developers that shows whether `qkeyhold-kdbx` can read a
database and write it again. It is in no bundle. It never shows a name, a value or a path.

```sh
dotnet run --project qkeyhold-tool/src -- info FILE
dotnet run --project qkeyhold-tool/src -- check FILE [options]
dotnet run --project qkeyhold-tool/src -- rewrite FILE TARGET [options]
```

| Command | Does |
|---|---|
| `info` | Shows version, cipher, compression and key derivation. Needs no password |
| `check` | Opens the database and counts groups, entries, history and attachments. `Read only` names why a save would lose or change something |
| `rewrite` | Opens the database, writes it to a new file and shows the settings and what needs KDBX 4.1. For mock databases only |

A path to a pipe, a socket or a device is refused.

`rewrite` replaces no file: `TARGET` must not exist. The new file belongs to the account
alone.

- When the write fails, or Ctrl+C ends it, the tool empties the new file and deletes it.
  A program killed in another way leaves a part of a file, which does not open.
- It deletes by name, and only an empty file. .NET has no way to delete the file it has
  open, so someone who may change the folder can put another empty file there at that
  moment, and the tool then deletes that one.

Options:

| Option of `check` and `rewrite` | Effect |
|---|---|
| `--key-file PATH` | Use this key file, at most 64 MiB |
| `--password-fd N` | Read the first line of descriptor N as the password. On Windows only 0 |
| `--no-password` | The database has no password. Needs `--key-file` |
| `--any-cost` | Lift the limits on the key derivation |
| `--convert` | `rewrite` only: write a KDBX 3.1 database as KDBX 4 |

Without `--password-fd` or `--no-password` the tool asks and shows nothing of what is
typed. There is no option and no variable for a password: other programs could read
it.

A typed password ends with Enter. One with a control character, or with more than 4,096
characters, is an error; use `--password-fd` for control characters.

| Exit status | Means |
|---|---|
| 0 | Done |
| 1 | Not read or not written; standard error names the reason |
| 2 | Command line not accepted |

`Console.ReadKey` of .NET keeps typed characters in memory that this program cannot
clear.

## Native build

The tool builds without the .NET runtime. Use a copy of the repository without its
`packages.lock.json` files, because the native compiler is not in them:

```sh
dotnet publish qkeyhold-tool/src -c Release -r linux-x64 -p:PublishAot=true -o OUT
```
