# QKeyhold User Guide

QKeyhold will be a password manager for `.kdbx` database files on Windows, macOS and
Linux. This version cannot open a database yet. Do not rely on it for real passwords
until a release says that you can.

## Start QKeyhold

Start `qkeyhold`, or `qkeyhold.exe` on Windows.

| Option | Effect |
|---|---|
| `-h`, `--help` | Show the options and exit |
| `-v`, `--version` | Show the version and exit |
| `-d`, `--debug <level>` | Log to standard error at this level: `error`, `warn`, `info`, `debug` or `trace`, or `1` (info), `2` (debug) or `3` (trace). The default is `warn` |
| `-l`, `--log` | Write the debug log file for this run |
| `--settings <dir>` | Keep the settings in this folder |

## Keyboard shortcuts

| Command | Windows and Linux | macOS |
|---|---|---|
| Exit | `Ctrl+Q` | `Cmd+Q` (Quit) |

On Windows and Linux, hold `Alt` and press the underlined letter to open a menu.

## Change the theme

Select **View > Theme**, then **System**, **Light** or **Dark**. **System**
follows the light or dark mode of the operating system.

## Settings folder

To open the folder, select **Help > Open Settings Folder**. **Help > About
QKeyhold** also names it. QKeyhold uses the first of these that applies:

| Mode | When | Settings folder |
|---|---|---|
| Chosen | You start QKeyhold with `--settings <dir>` | `<dir>` |
| Portable | `portable.txt` is in the QKeyhold folder | The QKeyhold folder |
| Per user | Otherwise | Windows: `%APPDATA%\QKeyhold`. macOS: `~/Library/Application Support/QKeyhold`. Linux: `$XDG_CONFIG_HOME/qkeyhold`, by default `~/.config/qkeyhold` |

The folder holds:

| File or folder | Contents |
|---|---|
| `qkeyhold.conf` | Settings, written the first time you change one |
| `qkeyhold.conf.invalid` | A copy of a settings file QKeyhold could not read |
| `logs` | Debug log files and crash files |

Only your account can read these files; on Windows the system and administrators can
too. On a Windows drive that stores no access rights, such as a FAT memory stick,
every account of the computer can read them. QKeyhold shows a message in the status
bar at the start. Choose a settings folder on another drive to protect them.

## Logs and troubleshooting

### QKeyhold does not start

On Linux, the message **it cannot reach a graphical display** means that QKeyhold has
no display to open its window on. Start it in a desktop session. The variable `DISPLAY`
names the display.

The message **your home folder is missing, or its path is not a full one** means that
QKeyhold cannot find your settings. Do one of these, then start QKeyhold again:

- Correct the home folder of your account, or the variable `HOME` (Windows:
  `USERPROFILE`).
- Name a settings folder with `--settings <dir>`.

The message **the value of --settings is not a usable folder** means that the value
names a file or a device. Name a folder; QKeyhold creates a missing one.

### Show the log

Select **Help > Show Log**. When QKeyhold logs a warning or an error, the status
bar shows a **Warnings** link that opens the same window.

### Write a debug log file

1. Select **Help > Debug Log File**. The status bar names the file.
2. Reproduce the problem.
3. Select **Help > Debug Log File** again to stop.
4. Select **Help > Open Log Folder** to find `qkeyhold.log`.

The setting stays on when you restart QKeyhold. To log one run only, start
QKeyhold with `--log`. When the file reaches 10 MiB, QKeyhold renames it to
`qkeyhold.log.1` and starts a new one.

### Report an issue

For a security problem, follow [SECURITY.md](../SECURITY.md) instead: an issue is
public.

Select **Help > Report an Issue**. QKeyhold copies the version and system
details to the clipboard and opens the issue page in your browser. Paste the
details into the report. They include the path of your settings folder, which can
hold your account name.

If QKeyhold closes after an error, attach the newest `crash-` file from the log
folder.

### Check for updates

Select **Help > Check for Updates** to open the page of the latest release in
your browser. QKeyhold does not check for updates itself.

## macOS menus

On macOS the menus are in the system menu bar. **About QKeyhold** and **Quit** are
in the **QKeyhold** menu.
