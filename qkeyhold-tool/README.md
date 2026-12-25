# qkeyhold-tool

A command-line tool for developers that shows whether `qkeyhold-kdbx` can read a
database. It is in no bundle. It never shows a name, a value or a path.

```sh
dotnet run --project qkeyhold-tool/src -- info FILE
dotnet run --project qkeyhold-tool/src -- check FILE [options]
```

| Command | Does |
|---|---|
| `info` | Shows version, cipher, compression and key derivation. Needs no password |
| `check` | Opens the database and counts groups, entries, history and attachments. `Read only` names why a save could lose something |

Options:

| Option of `check` | Effect |
|---|---|
| `--key-file PATH` | Use this key file, at most 64 MiB |
| `--password-fd N` | Read the first line of descriptor N as the password. On Windows only 0 |
| `--no-password` | The database has no password. Needs `--key-file` |
| `--any-cost` | Lift the limits on the key derivation |

Without `--password-fd` or `--no-password` the tool asks and shows nothing of what is
typed. There is no option and no variable for a password: other programs could read
it.

A typed password ends with Enter. One with a control character, or with more than 4,096
characters, is an error; use `--password-fd` for control characters.

| Exit status | Means |
|---|---|
| 0 | Read |
| 1 | Not read; standard error names the reason |
| 2 | Command line not accepted |

`Console.ReadKey` of .NET keeps typed characters in memory that this program cannot
clear.

## Native build

The tool builds without the .NET runtime. Use a copy of the repository without its
`packages.lock.json` files, because the native compiler is not in them:

```sh
dotnet publish qkeyhold-tool/src -c Release -r linux-x64 -p:PublishAot=true -o OUT
```
