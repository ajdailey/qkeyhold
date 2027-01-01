# QKeyhold User Guide

QKeyhold is a password manager for KeePass database files (`.kdbx`) on Windows, macOS and
Linux. It is in development: this version opens, shows and locks databases. It does not
show, copy or change passwords, and it does not search. Do not rely on it for real
passwords until a release says that you can.

## Start QKeyhold

Start `qkeyhold`, or `qkeyhold.exe` on Windows.

| Option | Effect |
|---|---|
| `-h`, `--help` | Show the options and exit |
| `-v`, `--version` | Show the version and exit |
| `-d`, `--debug <level>` | Log to standard error at this level: `error`, `warn`, `info`, `debug` or `trace`, or `1` (info), `2` (debug) or `3` (trace). The default is `warn` |
| `-l`, `--log` | Write the debug log file for this run |
| `--settings <dir>` | Keep the settings in this folder |

## Open a database

1. Select **File > Open File...** and choose the database, or select it under **Recent files**.
2. Enter the password. If the database needs a key file, select **Choose...** and choose the file.
3. Press `Enter` or select **Unlock**.

The database opens in a tab. To open another one, repeat the steps.

If the database does not open, the form says why and what to do. QKeyhold never saves the
password. It keeps the chosen key file in the form until you close the tab.

If a line above the entries says that the database is open for reading only, it also says
why. This version changes no database.

## Look at groups and entries

- Select a group to list its entries and those of its subgroups. The number beside a group
  counts both.
- Select an entry to show its details. A password shows as eight dots, whatever its length.
- Select the header of a column to sort by it. Select it again to turn the order around.
- To move the details, select **View > Details Below** or **View > Details on the Right**.
- To change the size of a part or column, drag the line beside it. In a narrow window with the
  details on the right, the table shows only the title and the user name.

A warning sign beside a text means that the text contains characters you cannot see.
Point at it, or look at the details, to see which ones.

## Lock a database

Select **File > Lock** to lock the database of the current tab, or **File > Lock All** to lock
every open database. The tab stays and asks for the password again. To remove it, select
**File > Close Tab**.

**Caution:** QKeyhold does not lock a database by itself. Lock it before you leave the
computer.

## macOS menus

On macOS the menus are in the system menu bar. **About QKeyhold** and **Quit** are
in the **QKeyhold** menu.

## Keyboard shortcuts

| Command | Windows and Linux | macOS |
|---|---|---|
| Open File | `Ctrl+O` | `Cmd+O` |
| Close Tab | `Ctrl+W` | `Cmd+W` |
| Lock | `Ctrl+L` | `Cmd+L` |
| Lock All | `Ctrl+Shift+L` | `Cmd+Shift+L` |
| Next Tab | `Ctrl+PgDn` | `Cmd+PgDn` |
| Previous Tab | `Ctrl+PgUp` | `Cmd+PgUp` |
| Exit | `Ctrl+Q` | `Cmd+Q` (Quit) |

On Windows and Linux, hold `Alt` and press the underlined letter to open a menu. While a
menu is open, a letter selects its command and shortcuts do nothing.

In an open database, `Tab` goes to the next part:

| Part | Keys |
|---|---|
| Groups | `Up` and `Down` select. `Right` opens a group and `Left` closes it |
| Column headers | `Left` and `Right` go to another column, `Enter` sorts by it. With `Shift`, `Left` and `Right` change its width |
| Entries | `Up`, `Down`, `PgUp`, `PgDn`, `Home` and `End` select |
| Details | The same keys scroll |
| A line between two parts | The arrow keys move it |

## Change the theme

Select **View > Theme**, then **System**, **Light** or **Dark**. **System**
follows the light or dark mode of the operating system.

## Settings folder

To open the folder, select **Help > Open Settings Folder**. **About QKeyhold** also
names it.

**Caution:** On a drive that stores no access rights, such as a FAT memory stick or a macOS
volume that ignores ownership, other accounts of the computer may be able to read the files
in this folder. QKeyhold then shows a message in the status bar at the start. To protect
the files, choose a settings folder on another drive with `--settings <dir>`.

QKeyhold uses the first of these folders that applies:

| Mode | When | Settings folder |
|---|---|---|
| Chosen | You start QKeyhold with `--settings <dir>` | `<dir>` |
| Portable | A file named `portable.txt` is in the folder of the QKeyhold program | The folder of the program |
| Per user | Otherwise | Windows: `%APPDATA%\QKeyhold`. macOS: `~/Library/Application Support/QKeyhold`. Linux: `$XDG_CONFIG_HOME/qkeyhold`, by default `~/.config/qkeyhold` |

The folder holds:

| File or folder | Contents |
|---|---|
| `qkeyhold.conf` | Settings, written the first time you change one |
| `qkeyhold.conf.invalid` | A copy of a settings file QKeyhold could not read |
| `logs` | Debug log files and crash files |

On other drives, only your account can read these files; on Windows the system and
administrators can too.

## Logs and troubleshooting

### QKeyhold does not start

Find the message in the terminal or in the window that opens, correct the problem and
start QKeyhold again.

| Message | Problem | What to do |
|---|---|---|
| **it cannot reach a graphical display** (Linux) | QKeyhold has no display to open its window on | Start QKeyhold in a desktop session. If you are in one, set the variable `DISPLAY` to its display, for example `:0` |
| **your home folder is missing, or its path is not a full one** | QKeyhold cannot find your settings | Correct the home folder of your account, or the variable `HOME` (Windows: `USERPROFILE`). Or name a settings folder with `--settings <dir>` |
| **the value of --settings is not a usable folder** | The value names a file or a device | Name a folder. QKeyhold creates a missing one |

### Show the log

Select **Help > Show Log**. When QKeyhold logs a warning or an error, the status
bar shows a **Warnings** link that opens the same window.

### Write a debug log file

To log one run only, start QKeyhold with `--log`. To log until you turn it off:

1. Select **Help > Debug Log File**. The status bar names the file.
2. Reproduce the problem.
3. Select **Help > Debug Log File** again to stop.
4. Select **Help > Open Log Folder** to find `qkeyhold.log`.

The setting stays on when you restart QKeyhold. When the file reaches 10 MiB, QKeyhold
renames it to `qkeyhold.log.1` and starts a new one.

### Report an issue

**Caution:** An issue is public. For a security problem, follow
[SECURITY.md](../SECURITY.md) instead. The details that QKeyhold copies include the path
of your settings folder, which can hold your account name. A crash file can contain
paths too. Remove what others must not see.

1. Select **Help > Report an Issue...**. QKeyhold copies the version and system
   details to the clipboard and opens the issue page in your browser.
2. Create an issue, describe the problem and paste the details.
3. If QKeyhold closed after an error, select **Help > Open Log Folder** and attach the
   newest `crash-` file.

### Check for updates

Select **Help > Check for Updates...** to open the page of the latest release in
your browser. QKeyhold does not check for updates itself.
