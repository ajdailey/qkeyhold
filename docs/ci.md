# CI

## Workflows

| Workflow | Runs on | Does |
|---|---|---|
| `ci.yml` | A push to `main`, a pull request, a manual start | The gate and a bundle check on each target |
| `codeql.yml` | The same, and weekly | CodeQL scanning of the C# sources and the workflows; skipped while the repository is private |

A push to any other branch starts no run.

## Targets per run

Every run covers all six targets. Start one by hand:

```sh
gh workflow run ci.yml --ref main
```

The Linux jobs install the pinned Semgrep and run the
[Semgrep rules](building.md#semgrep-rules); the other jobs skip them.

A new run on the same ref cancels the one in progress.

| Target | Runner |
|---|---|
| linux-x86_64 | `ubuntu-24.04` |
| linux-aarch64 | `ubuntu-24.04-arm` |
| windows-x86_64 | `windows-2025` |
| windows-aarch64 | `windows-11-arm` |
| macos-x86_64 | `macos-15-intel` |
| macos-aarch64 | `macos-15` |

## Bundle check

Each target publishes its bundle and starts it on its own runner.

| Platform | Passes when |
|---|---|
| Linux | `--version` prints, a window titled QKeyhold opens under Xvfb, and the program is still running 5 seconds later |
| Linux, new font | The same in an Ubuntu 26.04 container (`docker/new-font`) whose system has not read its fonts yet. `check-new-font.sh` runs it on any host with Docker |
| Windows | `--version` prints and the main window opens with its title |
| macOS | `--version` prints and the program is still running after 10 seconds |

## Coverage badge

The `linux-x86_64` job uploads the Cobertura report. On a push to `main`,
`publish-badge.sh` writes `coverage.svg` from it to the `badges` branch.
