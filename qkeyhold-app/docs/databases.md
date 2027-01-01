# Databases

How [qkeyhold-app](../README.md) opens, shows and locks databases. `MainController` does so when it gets a
`DatabaseDesk`: the view, the engine, the store and the clock.

| Class | Task |
|---|---|
| `DatabasesController` | Tabs, recent files, window title, commands |
| `DatabaseController` | One tab: the form, the unlock, the lock |
| `UnlockRequest` | One try to open a database, on a worker. It owns the password |
| `BrowseController` | Tree, table and details of the open database |
| `SearchController` | The search of a tab, on a worker |
| `FieldController` | Copies fields and shows hidden ones, one at a time |
| `ClipboardController` | The clipboard of all tabs: message, seconds left, clearing |
| `AutoLock` | Locks after a time without input, at a sleep and with the session |
| `Lane` | One kind of work at a time, whose late result reaches no view |
| `Upkeep` | Ends sessions and clears late results on a worker. It knows what has not ended yet |
| `WebAddress` | The computer a browser would go to |

## Unlock

1. `IDatabaseView.TakePassword` hands over what was typed, and the field is empty.
2. `UnlockRequest` waits until an earlier session with the same database has ended, opens the database, clears the password,
   then lists and sorts the entries.
3. The result comes to the UI thread, and the tab shows the database.

- After a failure the form shows why and what to do. The chosen key file stays with the tab, also
  after a lock, until the tab closes. Nothing saves or logs its path.
- A key file and nothing typed: `DatabaseSession.OpenAsync` tries the key file alone, and with an empty password only when that
  is a wrong key. Without a key file, nothing typed is an empty password.
- When the key costs more than `KeyDerivationLimits.Default`, the user is asked first and then enters the password again.

## Lock

`DatabaseController.Lock` works on the UI thread in this order. A step that fails is logged and stops no other.

1. End the unlock, the sort and the reading that run. Their results are cleared.
2. Hide a value that shows, take the list away from every row the view still holds, then clear details, table,
   tree, search and password.
3. End the session on a worker, which clears the key and the database.
4. Show the form.

Closing a tab and closing the window do the same without the form. Each of them clears the clipboard too.

`AutoLock` calls `DatabasesController.LockByItself`, which locks all tabs and also drops the choice of a file:

- `IMainView.InputComes` comes before the input takes effect. When the time is over, the input is refused.
- `Deadline` counts the clock that measures and the clock of the day. `OsTraits.Clock` measures a sleep too.
  A worker looks each second.
- `IDesktopWatch` tells of the sleep and the session. The answer to a sleep goes out after the sessions, a canceled unlock
  and late results have ended, and the picture of the locked window is on the screen. The picture is awaited for 1 second.
- A change the system stops telling of is a warning in the log, and its return a line.

What can stay in memory after a lock:

| Stays | Until |
|---|---|
| Strings of what was on the screen: rows, details, names of groups | The garbage collector uses the memory again |
| What was typed into the search | The same |
| Names of groups, fields and attachments, and tags, of the whole database | The same |
| The path of the chosen key file | The tab closes, then the garbage collector uses the memory again |
| The path of the database, in the tab and in the recent files | The program ends |

`LockMemoryTests` searches the memory of a process on Linux after a lock. It finds no password, and no title, user name,
address or note that was not on the screen, also after a search, a copy and a show. `WindowMemoryTests` of `qkeyhold-ui-avalonia` does the same with the real window.

## Search

- `EntrySearch` finds each word anywhere in an entry, in any order, without regard to case. It reads stored texts through one
  buffer, which it clears, and makes no string.
- A pattern has 250 ms for one text and 5 s for the whole search, checked before each text. The first timeout ends the search.
- A new key, another group and a lock end the search that runs. A late result reaches no view.

## Copied and shown values

- `EntryFields.Read` gives a value as `SecretText` for one action. The clipboard or the view disposes it.
- Only the value of this program is cleared from the clipboard. `ISecretClipboard` checks that.
- A clearing that fails is tried again after 2 seconds, then after growing times up to a minute, and by each lock. The
  exit tries again for up to 2 seconds. A copy that fails clears the value before it.
- A value shows for at most 30 seconds. Another entry, another tab, a lock and minimizing the window hide it, and so does
  each dialog, question or window to choose a file, before it shows. The log window hides nothing.
- At most 4,096 characters show, and at most 1,000,000 are copied.

## Rows, order and texts

- The rows are made when the view asks for them. A view asks for those on the screen and drops them after.
- The whole table is sorted on a worker when the column changes. A group change filters it on the UI thread.
- Text sorts in the language of the user by its first 128 characters. The keys are cleared after the sort.
- `ShownText.Marked` has the codes of characters nobody can see, or null.
- A user name, an address or notes that the file marks as protected show as eight dots. A title always shows.
- The table shows the computer of a web address, the details the whole address. An address that a browser would change or
  refuse shows as it is. A computer with letters outside ASCII has a mark with their codes.
- Texts have a largest length, and the details show at most 50 tags, 200 fields and 200 attachments.
