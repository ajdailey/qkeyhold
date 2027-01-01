# Architecture rules

`ArchitectureTests` and `CallRules` check the shipped assemblies and the developer tool. Do not delete or
loosen a rule to pass a build.

| Rule | Why |
|---|---|
| `qkeyhold-core` and `qkeyhold-app` reference no Avalonia assembly | Models and controllers are tested without a toolkit, and the view stays replaceable |
| `qkeyhold-core` depends on no other module | Layering |
| `qkeyhold-app` does not depend on the cryptography, the reader, the view or the launcher | Layering |
| The view does not depend on `QKeyhold.App.Controller` | A view raises events; the launcher connects the controller |
| `OperatingSystem` and `RuntimeInformation` only in `QKeyhold.Core.Util.Os` | Platform differences go through a class chosen once |
| `qkeyhold-kdbx` references `qkeyhold-core` only, and gets Argon2 and the stream ciphers through its interfaces. `qkeyhold-tool` references both and `qkeyhold-crypto` | The reader works without the program and without one implementation |
| `qkeyhold-crypto` references `qkeyhold-core` only, and of it `SecretBytes` and the interfaces for cryptography | Another program can use the module |
| BouncyCastle only in tests, which compare with it: no shipped module uses it or has it in its lock file | It keeps copies of keys that nobody can clear |
| Native calls (P/Invoke) only in `QKeyhold.Core.Util.Os` and namespaces ending in `.Platform` | A native call sits behind an interface with one class per platform, chosen once |
| `Task.Run`, `StartNew`, a task made with `new`, `Parallel`, `AsParallel`, threads, the thread pool and timers, `PeriodicTimer` included, only in `Workers`, and in `LaneCrew` for the lanes of Argon2 | A task outside `Workers` is not canceled at exit and its failure is lost |
| No `Wait`, `Result` or `GetResult` on a task or value task, `Process.WaitForExit`, `Thread.Sleep` or `Join`, and no blocking wait for a semaphore, wait handle, event, countdown, barrier, monitor or reader-writer lock, and no `SpinWait`, except in `Gui` after the UI loop has ended and in the held-file retry of `WindowsTraits` | A blocked UI thread freezes every window |
| `async void` only in event handlers | Its failure reaches no caller |
| The `Main` of each program registers `UnhandledErrors` | .NET prints the message of an error that nothing catches, and Windows writes a report with parts of the memory |
| `Window.ShowDialog` is called only in `Modal.Open`, which takes away the Minimize button | A minimized dialog leaves its owner blocked with nothing that says why |
| Files are moved, replaced and deleted only through `OsTraits` | On Windows a file another program holds open fails all three, and `OsTraits` tries again |
| No `Array.Clear`: `CryptographicOperations.ZeroMemory` clears | The compiler may leave out a clearing nobody reads after. It does not see `Span.Clear`, `Array.Fill` or a loop: do not use them for a secret either |
| Nothing reads `FileStream.Name` | A stream made from a handle, as `OsTraits.OpenOwnerOnly` returns on Windows, has no path there |
| Avalonia's `Dispatcher` only in `AvaloniaUiDispatcher` | One route onto the UI thread |
| `QKeyhold.Ui.Secrets` depends on no other QKeyhold namespace than `QKeyhold.Core.Security` and `QKeyhold.Core.Util.Os` | Another program can take the control for passwords as it is |
| `IPrivateText.CopyTo` and `DatabaseList.ReadField` are called only in the methods the rule lists: two of `EntryTexts`, `EntrySearch.Stored` and `EntryFields.Read` | The caller clears the copy of a title, user name, address or note, and makes a string only of what is on the screen |
| Only `Desktop`, `SecretClipboard`, `SecretField` and `SecretMouse` use the clipboard of the toolkit, and nothing starts to drag | A value of a database is marked and cleared again. The last two paste |
| `Tmds.DBus` only in `LinuxDesktopWatch`, `LinuxBus`, `LinuxSession` and `BusAddresses`, and no address of a bus on another computer in the code | The library opens its own sockets, which the rule on `System.Net` does not see |
| No `XmlUrlResolver`, `XDocument.Load`, `XmlDocument.Load`, `XslCompiledTransform.Load` or `NamedPipeClientStream` | They can reach another computer without a type of `System.Net` |
| Only `Desktop` uses the launcher of the toolkit, and no `HyperlinkButton` has a `NavigateUri`, in code or a view file | One place decides which pages and folders open |
| Only `FileChooser` opens the windows of the system to choose files and folders | It hides a shown password first |
| No `PasswordChar` or `RevealPassword` on a `TextBox`, in code or a view file | A text box keeps its text in strings, which cannot be cleared. Use `SecretField` |

`SecurityRules` checks what shipped code may call. Samples that break each rule
prove that it finds them.

| Rule | Why |
|---|---|
| Files are opened only by the types the rule lists, also by the name that `XmlReader`, `Bitmap`, `DataSet`, a certificate or a file of the toolkit takes; a new one is added after a review | Every place that takes a path is known |
| Nothing is created with default permissions: no `File.WriteAllText`, `File.Create`, `File.Copy` or the like. Files come from `OsTraits.OpenOwnerOnly`, or `CreateWithFolderAccess` for what the user saves, and folders from `OsTraits`; only those classes give a path to a `FileStream` or `StreamWriter`. `ConsolePassword` does too, for `/dev/fd`, which it reads | Settings and logs belong to one account from the start |
| Nothing calls `AtomicFile.WriteWithFolderAccess`, and only that calls `OsTraits.CreateWithFolderAccess` | A file of the program with the access of its folder could show settings or logs to other accounts |
| Processes start only in namespaces ending in `.Platform`, never with a command string or `UseShellExecute` | A shell would run text as a command |
| No own check of a TLS certificate | The system's check stays in force |
| `Marshal`, `NativeLibrary`, `Unsafe`, vector loads and stores without a bounds check, and other native memory only in `QKeyhold.Core.Util.Os` and namespaces ending in `.Platform` | Lengths are checked in one place |
| Nothing pins an existing object: no `Memory.Pin`, `ReadOnlyMemory.Pin`, `MemoryHandle`, `GCHandle` or `fixed`, platform code included. The one exception is `Memory.Pin` in `PinnedText` of `qkeyhold-kdbx`. `PinRules` checks calls, types and variables | A buffer of our own is allocated pinned. The XML parser of .NET allocates its text buffer itself, so one class pins and clears that |
| No code loaded, created or called by name | A name from data could choose it, and a native build cannot run it |

`SecretRules` reads names, types and compiled code, `async` bodies and lambdas included.
Samples break each rule.

| Rule | Why |
|---|---|
| No field, parameter, property or result with `password`, `passphrase`, `passcode`, `secret`, `MasterKey`, `PrivateKey`, `pass` or `pwd` in its name is a `string` | A string cannot be cleared |
| No method reads a string of an Avalonia control and makes a `SecretText`. A string handed to another method first is not found | The string stays in memory. Use `SecretField` |
| Only `SecretTransfer.MakeText` reads the characters of a `SecretText`, `SecretCharacters` or `SecretBuffer` and makes a string of characters. Characters handed to another method first are not found | The toolkit takes a text for the clipboard as a string only |
| Each UI loop runs after `OsTraits.RefuseRemoteBuses` in the same method | The toolkit connects to every bus that the environment names, also for the window of a start that failed |
| Each UI loop runs after `SecureKeyboard.Start`, inside a `finally` that ends it, and nothing ends it before the loop | Without the start, other programs on macOS can read typed passwords; without the end, the switch can stay on |

The first rule goes by names, so a secret in a variable called `text` passes it.

`StringRules` reads the calls in the compiled code. Every call into another module that
returns a string counts: a list of strings, a result of type `object`, a string parameter
by reference and a cast to a string too.

| Rule | Why |
|---|---|
| `qkeyhold-kdbx` and `qkeyhold-tool` make a string only in the methods the rule lists, each with what the string is; a new one is added after a review | No value of a field, attachment or key becomes a string |
| `qkeyhold-kdbx` uses no `StringBuilder` and no text writer | They keep characters in memory nobody clears |
| `QKeyhold.Core.Security` and `qkeyhold-crypto` make no string | They hold every secret |

The rule names methods and calls. It does not see one more string in a listed method, or a copy of
characters or bytes that nobody clears, such as one of `ToArray`.

`TypeRules` reads the types each compiled module names. Its samples name one in a
property, a parameter, a call, an `async` body and an `async` lambda.

| Rule | Why |
|---|---|
| No shipped module uses a type of `System.Net` | The program makes no network connection. Types without a connection are refused too |
| No shipped module uses `SecureString` | It is not encrypted on Linux and macOS, and each use of its text makes a copy to clear. `SecretText` and `SecretBytes` hold secrets |

`CryptographyRules` reads the compiled code. Samples break each rule, `async` bodies included.

| Rule | Why |
|---|---|
| Only `qkeyhold-crypto` holds cryptography of its own | One place to review, with one set of rules for clearing |
| In it, only `Vectors.Shuffle` calls `Vector128.Shuffle` on bytes | A native build for x86-64 replaces that call by a loop. Argon2 then takes twice as long as without vectors, and every result stays right |

The first rule finds rotations of numbers, vector types, and classes with a base or an interface of
`System.Security.Cryptography`. An algorithm made of other operations, such as a table with exclusive or,
passes it.

`KeyCopyRules` reads the compiled code. Samples break it, `async` bodies included.

| Rule | Why |
|---|---|
| In `qkeyhold-crypto` only `SecretWords` makes or keeps an array of numbers. No `ToArray`, `Clone`, `AllocateArray`, list or memory stream elsewhere, and no field with an array | Another array is neither pinned nor cleared, and the tests on clearing do not see it |

It does not see a copy on the stack, one in single fields, or one another module makes.

## Rules on tables of UUIDs and times

`IdTableRules` reads the compiled code of `qkeyhold-kdbx`.

| Rule | Why |
|---|---|
| Each `Dictionary`, `HashSet` and LINQ query with a `Guid` or `DateTime` as key, also inside a structure, takes an `IEqualityComparer`, or the structure has a `GetHashCode` of its own | Whoever made a file chose them, and can give thousands the same hash code. One small file then holds a thread for hours |

It does not see how good the comparer or the hash code is.

## Rules on calls

`CallRules` reads the calls and the uses of fields in the compiled code, `async` bodies, iterators and
lambdas included. In an `async` body it skips the one `GetResult` that belongs to
each `await`.

`CallRuleSamples` breaks each rule on purpose. A test fails when a rule misses one
of them, so add a sample with each new forbidden call.

## Busy cursor

`BusyCoverageTests` lists every place that starts a background task and what the
user sees meanwhile: the busy cursor, or nothing for upkeep.
A place that is not listed, and one that does not make the call that shows its
activity, fail the test.
