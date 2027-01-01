# Building

QKeyhold builds with the .NET SDK version pinned in `global.json`; another
version fails the gate. CI jobs are in [ci.md](ci.md).

## The gate

`scripts/check.sh` runs, in order:

1. `dotnet restore --locked-mode`, which fails when a `packages.lock.json` does
   not match the project files.
2. `dotnet csharpier check .`
3. `scripts/check-text.sh`, which fails when a view holds user-facing text
   instead of reading it from `Messages.resx`.
4. On Linux, `scripts/check-semgrep.sh`: the [Semgrep rules](#semgrep-rules).
5. A Release build. Compiler, analyzer and code style warnings are errors.
6. Every test, the [architecture rules](../qkeyhold-launcher/docs/architecture-rules.md)
   included. A coverage run starts with those rules, because the coverage
   collector adds its own code to the assemblies.

The view tests use Avalonia's headless platform and need no display. On a slow
computer, set `QKEYHOLD_TEST_WAIT_SECONDS` to raise the 30 s a test waits for an
event.

`HangWatchdog` ends a test that runs four times as long, 120 s by default. It prints
`HANG:` with the name of the test and ends the test process, so the run fails.

Every test project compiles the files in `qkeyhold-core/test/Support/`: the
watchdog, `TestSettings`, `TemporaryFolder`, `Wait` and `ChildProcess`, through which every test
starts another process.

| Command | Does |
|---|---|
| `dotnet csharpier format .` | Formats every C# and XML project file; run `dotnet tool restore` once first |
| `dotnet restore QKeyhold.slnx --force-evaluate` | Rewrites the lock files after a package change |
| `COVERAGE=1 scripts/check.sh` | The gate, plus an HTML and Cobertura coverage report in `dist/coverage/` |

`FullDriveTests` saves on a full drive. It is skipped unless
`QKEYHOLD_TEST_SMALL_DRIVE` names a folder on a drive of at most 1 GiB, which it fills:

| System | A small drive |
|---|---|
| Linux | `mount -t tmpfs -o size=16m tmpfs <folder>` as root, or `docker run --tmpfs` |
| macOS | `hdiutil create -size 64m -fs APFS -volname small small.dmg`, then `hdiutil attach small.dmg` |
| Windows | A virtual drive (VHDX) of 64 MB with NTFS |

`OpenDriveTests` has one test for a real drive that stores no access rights. It is skipped unless
`QKEYHOLD_TEST_OPEN_DRIVE` names a folder on one:

| System | A drive without access rights |
|---|---|
| Linux | As root: `mount -o loop,uid=<your number> fat.img <folder>` for an image from `mkfs.vfat` |
| macOS | `hdiutil create -size 64m -fs "MS-DOS FAT32" -volname OPEN open.dmg`, then `hdiutil attach open.dmg` |

`RecoveryRandomTests` runs edits, recovery files, saves and locks at random. It is explicit:
`dotnet test qkeyhold-kdbx/test --filter RecoveryRandomTests -- xUnit.Explicit=only`.
`QKEYHOLD_TEST_ROUNDS` sets the number of cases, 25 rounds each, and `QKEYHOLD_TEST_SEED` the first
seed. A failure names its seed.

The .NET SDK and Avalonia's build package report each build to their vendors.
The scripts, the container and CI turn that off. For a build started by hand, set
`DOTNET_CLI_TELEMETRY_OPTOUT=1` and `AVALONIA_TELEMETRY_OPTOUT=1`.

## Semgrep rules

`.semgrep/` holds one rule for each file, `<rule>.yaml`, with its test cases beside
it. `scripts/check-semgrep.sh` runs the test cases, checks that a `nosemgrep`
comment hides nothing, and scans every C#, shell and Python file. It fails on a
finding, on a file Semgrep cannot read and on a rule that runs into its time
limit. The scan opens no network connection.

| Rule | Finds |
|---|---|
| `child-path` | A path put together from a name that is not a constant |
| `process-shell` | A process started through a shell or with one command string |
| `accept-all` | A certificate, file or signature check that always succeeds |
| `regex-limit` | A fixed regular expression without `NonBacktracking` or a time limit; any other one without a time limit, or with `NonBacktracking` |
| `secret-compare` | A secret, tag or fingerprint compared by a call that stops early |
| `secret-text` | A secret in a log, an exception or a text |
| `silent-catch` | A `catch` that hides a failure without a comment that says why |
| `shared-temp` | A file in the shared temporary folder of the system |
| `open-create` | A file created through a link or with default permissions |
| `unsafe-parse` | XML or serialized data that can name a file, an address or a type |
| `suppression-reason` | An analyzer warning suppressed without a reason or for a whole project |
| `shell-safety`, `shell-temp`, `python-safety` | The same mistakes in scripts |

- Repair each finding. An exception needs a change of the rule, with a test case.
- Semgrep cannot read the pattern `is var (a, b)`. Write `is (var a, var b)`.
- The rules read text, so one platform's result holds for all. Semgrep has no build
  for macOS on x86_64 or Windows on ARM64, and the step is skipped off Linux.
- `scripts/install-tools.sh DIR` installs the pinned version on Linux; put `DIR` on
  `PATH`. It needs Python 3 with `venv`.
- To change the version, edit `scripts/tools.env` and regenerate
  `scripts/semgrep-requirements.txt` with the command in it.

## Bundles

`scripts/publish.sh` writes a self-contained bundle for each of the six targets
to `dist/bundle/<target>/`. Name targets to build only those:

```sh
scripts/publish.sh linux-x86_64 windows-aarch64
```

Any system publishes every target. The bundles are unsigned.

`.github/scripts/check-bundle.sh <target>` (Linux and macOS) and
`check-bundle.ps1 <target>` (Windows) start a bundle on its own platform and
check that it opens.

### License notices

Each bundle has `LICENSE`, `NOTICE` and `THIRD-PARTY-NOTICES.txt`, which names every
package in the bundles and has the license texts. `NoticesTests` fails when the lock file of
the launcher and that list differ, and `scripts/check.sh` on Linux when a text in
`qkeyhold-dist/src/notices/` is from another commit than its package. After a package or SDK
change:

1. `scripts/publish.sh linux-x86_64` fetches the packages and the .NET runtime. Its last step
   fails while the notices are out of date.
2. `scripts/notices.py` writes the file and opens no network connection. It stops at a package that
   has no part in `PARTS`, or whose texts in `qkeyhold-dist/src/notices/` are from another commit
   than the package.
3. For texts from another commit, take those of the repository and commit that the package names,
   set the commit in `PARTS`, and run `scripts/notices.py` again.

Tabler Icons are files in this repository, not a package. Their version is in `NO_PACKAGE` of
`scripts/notices.py` and in `NoticesTests`.

## Container build

`scripts/container.sh` (Linux and WSL) and `scripts/container.bat` (Windows)
run the same scripts in the image `docker/Dockerfile` defines. They need Docker
or Podman with compose, and no .NET SDK.

| Command | Runs |
|---|---|
| `scripts/container.sh` | The gate, then all six bundles into `dist/` |
| `scripts/container.sh check` | The gate, stopped after 90 minutes with exit status 124 |
| `scripts/container.sh shell` | A shell in the build image |

Add `--rebuild` before the command after a change to `docker/Dockerfile`,
`scripts/install-tools.sh`, `scripts/tools.env` or `scripts/semgrep-requirements.txt`.

## Icons

`tools/icons.sh` renders the PNG, `.ico` and `.icns` files from
`qkeyhold-dist/src/icons/qkeyhold.svg` and `qkeyhold-light.svg`. It needs
`icotool` and Python 3 with Pillow, PyGObject and the SVG loader of librsvg. The build uses
the committed files.
