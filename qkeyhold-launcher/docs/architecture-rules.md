# Architecture rules

`ArchitectureTests` and `CallRules` check the shipped assemblies and the developer tool. Do not delete or
loosen a rule to pass a build.

| Rule | Why |
|---|---|
| `qkeyhold-core` and `qkeyhold-app` reference no Avalonia assembly | Models and controllers are tested without a toolkit, and the view stays replaceable |
| `qkeyhold-core` depends on no other module | Layering |
| `qkeyhold-app` does not depend on the reader, the view or the launcher | Layering |
| The view does not depend on `QKeyhold.App.Controller` | A view raises events; the launcher connects the controller |
| `OperatingSystem` and `RuntimeInformation` only in `QKeyhold.Core.Util.Os` | Platform differences go through a class chosen once |
| `qkeyhold-kdbx` references `qkeyhold-core` and BouncyCastle, and `qkeyhold-tool` those two modules | The reader works without the program |
| BouncyCastle only in `qkeyhold-kdbx`, and in none of its public signatures | The library can be replaced in one module |
| Native calls (P/Invoke) only in `QKeyhold.Core.Util.Os` and namespaces ending in `.Platform` | A native call sits behind an interface with one class per platform, chosen once |
| `Task.Run`, `StartNew`, threads, the thread pool and timers, `PeriodicTimer` included, only in `Workers`. `Argon2` gives BouncyCastle a task factory, whose call waits for every task | A task outside `Workers` is not canceled at exit and its failure is lost |
| No `Wait`, `Result` or `GetResult` on a task or value task, `Process.WaitForExit`, `Thread.Sleep` or `Join`, and no blocking wait for a semaphore, wait handle, event, countdown, barrier or monitor, except in `Gui` after the UI loop has ended and in the held-file retry of `WindowsTraits` | A blocked UI thread freezes every window |
| `async void` only in event handlers | Its failure reaches no caller |
| Files are moved, replaced and deleted only through `OsTraits` | On Windows a file another program holds open fails all three, so the seam tries again |
| No `Array.Clear`: `CryptographicOperations.ZeroMemory` clears | The compiler may leave out a clearing nobody reads after. No rule sees which array holds a secret, so it covers all. It does not see `Span.Clear`, `Array.Fill` or a loop |
| Nothing reads `FileStream.Name` | A stream made from a handle, as `OsTraits.OpenOwnerOnly` returns on Windows, has no path there |
| Avalonia's `Dispatcher` only in `AvaloniaUiDispatcher` | One route onto the UI thread |

`SecurityRules` checks what shipped code may call. Samples that break each rule
prove that it finds them.

| Rule | Why |
|---|---|
| Files are opened only by the types the rule lists; a new one is added after a review | Every place that takes a path is known |
| Nothing is created with default permissions: no `File.WriteAllText`, `File.Create`, `File.Copy` or the like. Files come from `OsTraits.OpenOwnerOnly` and folders from `OsTraits`; only those classes give a path to a `FileStream` or `StreamWriter`. `ConsolePassword` does too, for `/dev/fd`, which it reads | Settings and logs belong to one account from the start |
| Processes start only in namespaces ending in `.Platform`, never with a command string or `UseShellExecute` | A shell would run text as a command |
| No own check of a TLS certificate | The system's check stays in force |
| `Marshal`, `NativeLibrary`, `Unsafe`, vector loads and stores without a bounds check, and other native memory only in `QKeyhold.Core.Util.Os` and namespaces ending in `.Platform` | Lengths are checked in one place |
| No code loaded, created or called by name | A name from data could choose it, and a native build cannot run it |

`SecretRules` reads names and types, fields of `async` bodies and lambdas included.
Samples break each rule.

| Rule | Why |
|---|---|
| No field, parameter, property or result with `password`, `passphrase`, `passcode`, `secret`, `MasterKey`, `PrivateKey`, `pass` or `pwd` in its name is a `string` | A string cannot be cleared |

The rule goes by names, so a secret in a variable called `text` passes it.

`StringRules` reads the calls in the compiled code. Every call into another module that
returns a string counts: a list of strings, a result of type `object`, a string parameter
by reference and a cast to a string too.

| Rule | Why |
|---|---|
| `qkeyhold-kdbx` and `qkeyhold-tool` make a string only in the methods the rule lists, each with what the string is; a new one is added after a review | No value of a field, attachment or key becomes a string |
| `qkeyhold-kdbx` uses no `StringBuilder` and no text writer | They keep characters in memory nobody clears |
| `QKeyhold.Core.Security` makes no string | It holds every secret |

What the rule does not see:

- One more string in a listed method, because the list names methods.
- Characters copied into a string that exists already.
- A type that holds a string inside, such as `Uri`.
- A copy of bytes or characters nobody clears, such as one of `ToArray`.

The text the compiler writes for a record counts only where it has a member made of
characters.

`TypeRules` reads the types each compiled module names. Its samples name one in a
property, a parameter, a call, an `async` body and an `async` lambda.

| Rule | Why |
|---|---|
| No shipped module uses a type of `System.Net` | The program makes no network connection. A type without a connection, such as `WebUtility`, is refused too |
| No shipped module uses `SecureString` | It is not encrypted on Linux and macOS, and each use of its text makes a copy to clear. `SecretText` and `SecretBytes` hold secrets |

## Rules on calls

`CallRules` reads the calls in the compiled code, `async` bodies, iterators and
lambdas included. In an `async` body it skips the one `GetResult` that belongs to
each `await`.

`CallRuleSamples` breaks each rule on purpose. A test fails when a rule misses one
of them, so add a sample with each new forbidden call.

## Busy cursor

`BusyCoverageTests` lists every place that starts a background task and what the
user sees meanwhile: the busy cursor, or nothing for upkeep.
A place that is not listed, and one that does not make the call that shows its
activity, fail the test.
