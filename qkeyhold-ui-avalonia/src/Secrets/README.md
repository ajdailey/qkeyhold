# Secret field

`SecretField` takes a password, passphrase or key. The characters go straight into
memory that is cleared, and leave it only as a `SecretText`. The folder uses Avalonia, `SecretText`, and `DeadKeysNeedInputMethod` and `SecureKeyboard`
of `OsTraits`, and nothing else of the program.

## Use

| Member | Task |
|---|---|
| `Take()` | Hands the text to the caller, who disposes it, and clears the field. It throws while `IsPasting` |
| `Clear()` | Clears the text and drops a paste that still waits |
| `Load(text)` | Puts a stored text there exactly as it is. False means that nothing changed |
| `State` | `Untouched`, `Edited` by the user, or `Lost` after the field cleared a text itself |
| `Changed`, `UserEdited` | The text or `State` changed; the user changed it |
| `Refused` | A text was not taken, and why. Show a message: the field shows none |
| `IsPasting`, `PasteEnded` | A pasted text is on its way, and it ended; `Taken` tells whether a text came |
| `HasInvisible`, `IsCapsLockOn` | Show a notice while one is true |
| `HasSameText(other)`, `Read(value, read)` | Compares two fields; shows the text to a callback |
| `Texts` | The words of the field. Set its name with `AutomationProperties.Name` |

- Use the field on the UI thread. Every call from another one throws before it changes anything.
- A handler of `UserEdited`, `Changed` or `Refused` must not change the text of the field it
  is told about. Post such a change.
- A lock calls `Clear` on each field, each in its own `try`, and removes the view after that.
- Do not call `Load` on a field that is in no window: nothing clears it there.
- Do not bind the text, log it or its length, or keep it in a `string`.
- When the user presses Enter while `IsPasting`, wait for `PasteEnded`, and submit only when
  `Taken` is true. `UserEdited` of any field of the form ends the wait.
- To edit a stored password, call `Load`, and after `false` do not save from the field. Save
  only when `State` is `Edited`.

**The field clears itself when it leaves its window**, also when the user changes to another
tab of a `TabControl`. `State` is then `Lost`, also after the user types. Do not save while it
is. Either call `Load` again when the field is back in a window, or tell the user and call
`Clear`.

To show a secret that is not edited, use `SecretPresenter` alone: it reads the text through a
`SecretSource` for each picture and keeps only the places of the characters.

## Behavior

- Copy, cut, drag and undo do not exist, also while the text shows.
- A paste drops line ends at the end. A text with a line end elsewhere, with another control
  character or longer than `LargestLength` is refused as a whole.
- A hidden text shows one mark for each character, so the screen shows its length.
- A screen reader gets the name and the state, never the text or its length. Another program
  can fill in an empty field.
- On Windows and Linux the field turns the input method off, so it learns nothing. Characters
  that only an input method can write come in by paste. macOS needs it for dead keys, and there
  it learns each key.

## Secure keyboard entry

On macOS a program with the right to monitor the keyboard gets each key, unless the program in
front has turned on secure event input. `SecureEntry` turns it on while the field has the focus
and its window is active. Windows and Linux have no such switch.

- The program calls `OsTraits.Current.SecureKeyboard.Start` before it creates the application
  and keeps the result in a `using` around the UI loop. Without `Start` nothing is protected.
- A failure is told once to the function given to `Start`. Typing goes on.
- The system calls are not thread safe: use `SecureKeyboard` on the UI thread.

## Copies that stay

`SecretBuffer` clears its memory on each change, on growth, on `Clear` and when it is
collected. These copies belong to the toolkit or the system and cannot be cleared:

| Copy | Contents | Until |
|---|---|---|
| `TextInputEventArgs.Text`, key names in `KeyEventArgs` | One character each | The garbage collector reuses the memory |
| X11 key buffer of Avalonia | The last key | The next key |
| The system's own objects for a key: `NSEvent` and `NSString` on macOS, the message queue on Windows | The last keys | The system reuses the memory |
| Pasted `string`, and the system's clipboard | The whole text | Garbage collection; the next copy by the user |
| Text set by another program through the accessibility tree | The whole text | Garbage collection |
| Glyph numbers in Avalonia and Skia, only while the text shows | One character each | The next picture and garbage collection |
| HarfBuzz buffer, only for a shown character of several code points | That character | The next text that is shaped |
| Skia's glyph cache, only while the text shows | Which characters appeared, without order | The cache drops them |
| The picture on the screen and in the graphics memory | What the user sees | The next picture |

`SecretMemoryTests` searches the memory of the process on Linux. After typing it finds the
field's own buffer alone, and nothing after `Take`.
