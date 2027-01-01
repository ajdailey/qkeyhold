<picture>
  <source media="(prefers-color-scheme: dark)" srcset="qkeyhold-dist/src/icons/qkeyhold.svg">
  <img src="qkeyhold-dist/src/icons/qkeyhold-light.svg" alt="QKeyhold logo" width="96" height="96">
</picture>

# QKeyhold

[![CI](https://github.com/ajdailey/qkeyhold/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/ajdailey/qkeyhold/actions/workflows/ci.yml)
[![Coverage](https://raw.githubusercontent.com/ajdailey/qkeyhold/badges/coverage.svg)](https://github.com/ajdailey/qkeyhold/actions/workflows/ci.yml?query=branch%3Amain)
[![CodeQL](https://github.com/ajdailey/qkeyhold/actions/workflows/codeql.yml/badge.svg?branch=main)](https://github.com/ajdailey/qkeyhold/security/code-scanning)
[![License](https://img.shields.io/github/license/ajdailey/qkeyhold)](LICENSE)

QKeyhold is a free, open-source password manager for Windows, macOS and Linux that
works with KeePass database files (`.kdbx`). It is in development. This version opens
a database with a password, a key file or both, finds entries, shows and copies their
fields, and locks the database by itself when you are away. It does not change databases.

- Your passwords stay in a file you keep. No account and no server is needed.
- The file is the one that KeePass, KeePassXC and other compatible programs use.
- It is being written from the published file format, without code from those
  programs.
- It makes no network connection and has no telemetry.

Do not rely on it for real passwords until a release says that you can.

## Command line

```text
qkeyhold [options]
```

| Option | Effect |
|---|---|
| `-h`, `--help` | Show the options and exit |
| `-v`, `--version` | Show the version and exit |
| `-d`, `--debug <level>` | Log to standard error at this level: `error`, `warn`, `info`, `debug` or `trace` |
| `-l`, `--log` | Write the debug log file for this run |
| `--settings <dir>` | Keep the settings in this folder |

QKeyhold exits with status 2 when it does not accept the command line.

## Building

Build with the .NET SDK version in `global.json`. On Linux, run the checks
under a virtual display:

```sh
xvfb-run -a -s "-screen 0 1280x1024x24 -noreset" scripts/check.sh
```

[docs/building.md](docs/building.md) covers formatting, coverage, bundles and
the container build; [docs/ci.md](docs/ci.md) covers the CI jobs.

## Targets

| Target | .NET runtime identifier |
|---|---|
| linux-x86_64 | `linux-x64` |
| linux-aarch64 | `linux-arm64` |
| windows-x86_64 | `win-x64` |
| windows-aarch64 | `win-arm64` |
| macos-x86_64 | `osx-x64` |
| macos-aarch64 | `osx-arm64` |

Each bundle carries the .NET runtime, so it needs no installed .NET.

## Layout

| Path | Contents |
|---|---|
| `qkeyhold-core/` | Settings folder rules, differences between operating systems, background workers, safe files and paths, logs, secrets, saving with backups, the interfaces for reading and writing a database; no Avalonia |
| `qkeyhold-crypto/` | Argon2, ChaCha20 and Salsa20 |
| `qkeyhold-kdbx/` | Reads, changes and writes `.kdbx` databases |
| `qkeyhold-tool/` | Developer tool that checks whether a database can be read and written; in no bundle |
| `qkeyhold-app/` | Command line, commands and shortcuts, settings, controllers, view contracts, user-facing text; no Avalonia |
| `qkeyhold-ui-avalonia/` | Avalonia views and the UI thread dispatcher |
| `qkeyhold-launcher/` | Entry point, composition, architecture tests |
| `qkeyhold-dist/` | Sources of the application icon and the icons of entries and groups |
| `docker/`, `compose.yaml`, `scripts/` | The gate, bundles and the container build |
| `.semgrep/` | Rules for code no compiler warning finds, with their test cases |
| `.github/` | The `ci` and `codeql` workflows, the scripts their steps run, Dependabot configuration |
| `tools/icons.sh` | Renders the application icon from `qkeyhold-dist/src/icons/*.svg` |

## Documents

| Document | Covers |
|---|---|
| [`docs/user-guide.md`](docs/user-guide.md) | Opening, searching and locking a database, copying passwords, preferences, options, shortcuts, themes, settings folder, logs, reporting an issue |
| `<module>/README.md` | The module's contents and contracts |
| [`qkeyhold-launcher/docs/architecture-rules.md`](qkeyhold-launcher/docs/architecture-rules.md) | The architecture rules and their reasons |
| [`qkeyhold-kdbx/docs/format.md`](qkeyhold-kdbx/docs/format.md) | What the published KDBX format leaves open, and how each gap was settled |
| [`docs/building.md`](docs/building.md) | Build commands, formatting, coverage, bundles, container build |
| [`docs/ci.md`](docs/ci.md) | CI jobs and targets, coverage badge |
| [`SECURITY.md`](SECURITY.md) | Reporting a security problem privately |
| [`LICENSE`](LICENSE), [`NOTICE`](NOTICE) | The Apache License 2.0; licenses of shipped components |
| [`THIRD-PARTY-NOTICES.txt`](THIRD-PARTY-NOTICES.txt) | The license texts of those components |
