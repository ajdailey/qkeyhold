# Databases

How [qkeyhold-app](../README.md) opens, shows and locks databases. `MainController` does so when it gets a
`DatabaseDesk`: the view, the engine, the store and the clock.

| Class | Task |
|---|---|
| `DatabasesController` | Tabs, recent files, window title, commands |
| `DatabaseController` | One tab: the form, the unlock, the lock |
| `UnlockRequest` | One try to open a database, on a worker. It owns the password |
| `BrowseController` | Tree, table and details of the open database |
| `Lane` | One kind of work at a time, whose late result reaches no view |
| `Upkeep` | Ends sessions and clears late results on a worker |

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
2. Take the list away from every row the view still holds, then clear details, table, tree and password.
3. End the session on a worker, which clears the key and the database.
4. Show the form.

Closing a tab and closing the window do the same without the form.

What can stay in memory after a lock:

| Stays | Until |
|---|---|
| Strings of what was on the screen: rows, details, names of groups | The garbage collector uses the memory again |
| Names of groups, fields and attachments, and tags, of the whole database | The same |
| The path of the chosen key file | The tab closes, then the garbage collector uses the memory again |
| The path of the database, in the tab and in the recent files | The program ends |

`LockMemoryTests` searches the memory of a process on Linux after a lock. It finds no password, and no title, user name,
address or note that was not on the screen. `WindowMemoryTests` of `qkeyhold-ui-avalonia` does the same with the real window.

## Rows, order and texts

- The rows are made when the view asks for them. A view asks for those on the screen and drops them after.
- The whole table is sorted on a worker when the column changes. A group change filters it on the UI thread.
- Text sorts in the language of the user by its first 128 characters. The keys are cleared after the sort.
- `ShownText.Marked` has the codes of characters nobody can see, or null.
- A user name, an address or notes that the file marks as protected show as eight dots. A title always shows.
- The table shows the computer of a web address, the details the whole address.
- Texts have a largest length, and the details show at most 200 tags, fields and attachments each.
