# qkeyhold-kdbx

Reads KeePass databases (`.kdbx`) of version 3.1, 4.0 and 4.1, changes them in memory
and writes them to a stream as 4.0 or 4.1. It opens and replaces no file itself.
The module references `qkeyhold-core` only. Its reader and writer get Argon2 and the
stream ciphers as `IArgon2` and `IStreamCiphers`, which
[`qkeyhold-crypto`](../qkeyhold-crypto/README.md) implements. [`qkeyhold-launcher`](../qkeyhold-launcher/README.md) composes them for the
program, which has no window for databases yet; [`qkeyhold-tool`](../qkeyhold-tool/README.md) uses the module.

| Namespace | Contents |
|---|---|
| `QKeyhold.Kdbx` | `KdbxReader` and `KdbxWriter`, which implement `IDatabaseReader` and `IDatabaseWriter` of `qkeyhold-core`. `KdbxLimits` |
| `Model` | `KdbxDatabase` and everything a file holds. Other modules read it; only `Editing` and `Merging` change it |
| `Editing` | `KdbxEditor`: every change of a database. `DatabaseSnapshot`: a copy for the recovery file and for a merge |
| `Listing` | `KdbxList`: groups and entries for browsing, see [Browsing](../qkeyhold-core/README.md#browsing). Its texts are the `SecretValue` of the database |
| `Merging` | `KdbxMerger`, which implements `IDatabaseMerger` of `qkeyhold-core`: a plan and its use |
| `Format` | Header, dictionaries, key derivation settings, inner header |
| `Crypto` | Composite key, key files, AES-KDF, the range of Argon2, keys of the file, the inner cipher |
| `IO` | Blocks, encryption and gzip in both directions, the count of expanded bytes, `SecretBuffer` |
| `Memory` | `SecretPool`: the values of an open database. `ModelSize`: the memory its parts take |
| `Xml` | The document, read and written once from start to end |

Documents:

| Document | Covers |
|---|---|
| [`docs/format.md`](docs/format.md) | What the published format leaves open, and how each gap was settled |
| [`docs/fixtures.md`](docs/fixtures.md) | The databases of the tests: client, version, settings, mock password |

## Opening a database

1. Read the header. KDBX 4: compare its SHA-256.
2. Make the composite key from the password and the key file.
3. Compare the cost of the key derivation with the caller's limits. Over them,
   `Open` returns `OverLimit` and derives nothing.
4. Derive the keys.
5. KDBX 4: verify the HMAC of the header. KDBX 3.1: decrypt and compare the start
   bytes.
6. Verify each block, then decrypt (KDBX 4), or decrypt and compare its SHA-256
   (KDBX 3.1). Expand, read the inner header and the document.
7. Read to the last block and the padding.

| Check that fails | Error | Certain |
|---|---|---|
| SHA-256 of a KDBX 4 header; header hash in a KDBX 3.1 document | `DamagedHeader` | Yes |
| HMAC of the KDBX 4 header | `WrongKey` | Yes, unless someone changed the file on purpose |
| Start bytes of KDBX 3.1 | `WrongKeyOrDamaged` | No: the format cannot tell them apart |
| Block | `DamagedContent` | Yes |

KDBX 3.1 has checksums but no authentication: someone without the password can
change such a file, and it can open without an error.

## What a file may cost

The values come from a file nobody has authenticated, so each is compared before
memory or time is spent. A value over a limit is refused, never lowered.

`KeyDerivationLimits.Default`, which the caller can replace:

| Limit | Value | Reason |
|---|---|---|
| AES-KDF rounds | 500 million | About half a minute. KeePass suggests 600,000 |
| Argon2 memory | 1 GiB | KeePass suggests 64 MiB; more endangers a computer with 4 GiB |
| Argon2 memory times passes | 16 GiB | About half a minute of processor time |
| Argon2 lanes | 64 | Each can run on a thread |

`KdbxLimits`, which are fixed:

| Limit | Value | Reason |
|---|---|---|
| Header | 16 MiB, 1,024 fields, 4,096 items for each dictionary | Plugins store little there |
| Expanded content | 512 MiB | Room for about 480,000 versions of an entry |
| Memory of the open database, as `ModelSize` counts it | 1.25 GiB | Text takes two bytes for each character, so a database can need more than its content |
| One block | 256 MiB | Clients write 1 MiB |
| One tag, or one text that becomes a string | 4 MiB | The XML parser holds it whole, several times |
| Depth of the document | 256 | The reader of groups is recursive |
| Elements | 32 million | An entry has about 33, so the content limit ends a normal database first |
| Entries with history, groups, attachments, unknown elements | 1,000,000 each | More than the content limit leaves room for |
| Key file in XML | 64 KiB | Key files have a few hundred bytes. More is `KeyFileTooLarge` |

100,000 entries with 3 older versions each open and hold about 0.5 GiB. While a file opens, the
process can take 2 to 3 times what the database holds afterwards.

`KdbxReader.Open` and `Inspect` take a `CancellationToken`. After a cancel or a failure in compressed
content, `Open` reads the rest for up to 1 s before it returns, to overwrite what the expansion holds.

## The model

- Every text is kept with all its characters, invisible ones included. Clean it with
  `HostText` where it is shown.
- A property is null when the file does not have the element.
- An element the model has no place for is kept in `UnknownElements` of its parent, and a save
  writes it back.
- `ReadOnlyReasons` says why a save would lose or change something. `KdbxEditor` and
  `KdbxWriter` refuse the database while it is not empty.
- What the model cannot hold and no known client writes is refused as `InvalidContent`, such as a
  comment or an encoding other than UTF-8.
- `SecretValue.Read` gives the bytes to a function; `ToBytes` and `ToText` return a copy
  the caller disposes. Any thread may read, and any thread may dispose the database. A
  read that is running sees its whole value, and a later one throws `ObjectDisposedException`.

| Reason | Found in the file |
|---|---|
| `NewerVersion` | A minor version above 4.1 |
| `UnknownHeaderItem` | A known header field or dictionary with other content than the format has, or a field of the other version |
| `UnknownInnerHeaderItem` | An attachment with an unknown flag |
| `UnknownContent` | A known element twice, in a wrong place or in a namespace; an unknown attribute of a known element; text between elements; an attribute `Ref` in an unknown element, as a save numbers the attachments anew |
| `UnreadableValue` | A number, time, choice or identity in a wrong form |
| `MissingContent` | A group or an entry without its UUID, or an attachment without content |
| `TrailingData` | Bytes behind the end |

Other elements, fields of both headers and dictionary items that the format does not have
are no reason: an edit and a save keep them.

## Changing a database

`KdbxEditor` makes each change as one operation: as a whole, or not at all with an
`EditException`. `Change` gives the caller a draft, and the entry or group takes its
content after the function has returned. A draft used later throws
`InvalidOperationException`. So does a second operation or write at the same time.

| Operation | Effect |
|---|---|
| `AddGroup`, `AddEntry` | New random UUID, times of now |
| `Change` | An entry keeps its old content as a version, unless nothing is different. Then the oldest versions above `HistoryMaxItems` or `HistoryMaxSize` go; no value and -1 are no limit |
| `Change` of the database | Name, description, custom data and icons. A removed icon goes from every group, entry and version, and into `DeletedObjects` |
| `Move` | Sets `PreviousParentGroup` and `LocationChanged`, always to a later time than the last move. Within the same group only the order changes |
| `Duplicate` | New UUIDs, no history |
| `Recycle` | Moves to the recycle bin, which is created when missing. Returns false, and changes nothing, when the database uses no bin or the item is in it |
| `Restore` | Moves back to the previous group, or to the root group when that is gone |
| `Delete`, `EmptyBin` | For good. Each entry and group is added to `DeletedObjects` |
| `RestoreVersion` | The present content becomes a version, and the restored one stays in the history |
| `DeleteVersion` | For good |

- Attachments of the same content share one value.
- A text that is not protected can hold no control character but tab and line ends, and
  not U+FFFE or U+FFFF. `KdbxEditor.IsStorable` tells. A protected value can.
- An edit is refused with `TooDeep` for groups below level 200 or for content nested beyond
  the depth limit, and with `TooLarge` for more memory or a higher count than the reader takes.
- Only the save checks the size of the content, so `Write` can return `TooLarge` after edits that
  were accepted. The database stays as it is: delete versions or items and save again.
- Replaced and deleted values stay in memory until the database is disposed and count against the
  memory limit. `Delete`, `EmptyBin` and `DeleteVersion` work at that limit too, but only a save and
  a new `Open` make room.
- `DeletedObjects` holds 1,000,000 notes at most, and a deletion drops the oldest ones above that.
- Custom data and icons get a time of change only when they had one or the database is
  KDBX 4.1, and icons a name only when the caller gives one: both need 4.1.
- An icon is an image nobody has checked. A decoder needs limits of its own.

## Merging two versions

`KdbxMerger.Plan` compares the open database with another version and makes the whole result, which
`Apply` puts in place as one edit. [`qkeyhold-core`](../qkeyhold-core/README.md#merging) has the use.

- An entry that was changed in both: the version changed last wins as a whole, and the other one goes into
  the history. Fields are never mixed.
- An entry or a group that one version deleted, threw into the recycle bin or moved: the later action wins.
- Some programs give everything a new time of its last move when they open a file, and the settings a new time
  of their change. The merge ignores such times: a deletion or a move elsewhere holds unless the item was
  changed later, and the settings of the other version win.
- Settings, names, icons and custom data: the newer one wins, and what only one version has stays.
- The limits of the history apply. A version with a wrong clock can win or lose by it.

Before anything changes, the plan names every difference and everything that will be gone, including the
number of earlier versions that the result does not have.

| No plan | Reason |
|---|---|
| `ReadOnly`, `OtherReadOnly` | One of the two has a `ReadOnlyReason` |
| `RepeatedId` | Two groups or two entries of one version have the same UUID |
| `RootMoved` | The root group of one is below the root of the other |
| `TooLarge` | A save of the result would be `TooLarge`, or the memory limit has no room |

`Plan` copies the open database first, and edits wait for that. `Apply` replaces all objects at once: look
groups and entries up again by their UUID. A cancel ends both and changes nothing. With 100,000 entries in
each version a plan takes some seconds and up to 2 GiB.

## Writing a database

`KdbxWriter.Write` takes the database, a stream and a `DerivedKey`: the one `Open`
returned, so that no key derivation runs, or a new one of `DeriveKey` with a new salt.

| Point | What is written |
|---|---|
| Version | 4.0, or 4.1 when the database had it or its content needs it. `Written.NewerContent` names that content: tags of a group, `QualityCheck` off, name or time of an icon, time of a custom data item |
| Version 3.1 | Refused as `OldVersion` until the caller sets `convertsOldVersion`. It becomes 4.0 or 4.1, and the key derivation stays unless the caller derives another key |
| Cipher, compression, cost | As in the header of the database |
| Master seed, start value or nonce, key of the protected values | New for every write, from `RandomNumberGenerator` |
| Protected values | ChaCha20 |
| Attachments | Each content once. One that no entry or version refers to is left out |
| Unknown elements, header fields and dictionary items | As they were read, elements at their place among the others. Known elements go into the order of the schema |
| Times | Whole seconds; a fraction is dropped |
| `Generator` | `QKeyhold` |

- Only `Written` means a good file. The caller discards the target after every other
  result and every exception.
- After `Written`, `Open` takes the file under the same `KdbxLimits`: the writer counts as the
  reader does and refuses the rest as `TooLarge`.
- `DeriveKey` refuses a cost that other clients do not take as `UnsupportedKeyDerivation`: a new key
  needs 1 to 2^31 - 2 rounds or passes, and Argon2 in the range of its RFC.
- When the database is disposed on another thread meanwhile, the write ends with `Closed` or has
  every value.

### A copy for the recovery file

`KdbxDatabase.Snapshot` copies the database in memory, so that the copy can be written during
later edits and during a save.

- The copy shares the protected values, which never change. Disposing the original clears them
  for both; a write of the copy then ends with `Closed`.
- It returns null while an edit runs. An edit that starts during the copy waits for it, about a
  second with 100,000 entries.
- The note of the caller is one item of custom data, `QKeyhold.Recovery`, which makes the file
  KDBX 4.1. `TakeNote` removes it and restores the version of before, so a recovered KDBX 3.1
  database is still converted only with consent.
- `KdbxReader.Fits` tells from the start of a file whether it opens with a derived key.
- `Freeze` ends all edits for good. Reads, copies and writes go on.

## Where a secret can outlive its buffer

`SecretText`, `SecretBytes`, `SecretBuffer` and `SecretPool` hold pinned arrays and
clear them. The places below keep a copy that nothing here can clear. It stays until
the memory is used again. The garbage collector can also move such an array and leave
the old bytes, so the number of copies has no bound.

| Place | Keeps | Exposes |
|---|---|---|
| `XmlReader`, when a name, a character reference or the blanks in a tag are longer than 4,096 characters | The start of that text and nothing in front of it, when a collection moved the longer array before it was pinned | No value. No known client writes such a text |
| `XmlReader`, for an XML key file that names another encoding than UTF-8 or is broken | The text of the file | The key file |
| `GZipStream`, when `Open` ends early and the rest of the content is damaged, too large for 1 s or the limit, or cannot be read | The last 32 KiB of the content, in native memory. Zeros follow as far as the expansion takes them | What is in that part. In KDBX 4 the start of the content has the key of the protected values |
| `Aes`, `HMACSHA256`, `IncrementalHash` of .NET | Keys in native memory. .NET clears them on `Dispose` | Nothing after that |
| `KdbxHeader`, the inner key of KDBX 3.1 | The key of the protected values, which that format stores unencrypted | Every protected value whose encrypted form is known |
| What [`qkeyhold-crypto`](../qkeyhold-crypto/README.md) lists | Parts of single blocks, registers | See there |
| Stacks, where the compiler keeps registers and the runtime saves them when it pauses a thread | Rarely half of the key of a key file, or a short piece of the document | Nothing without the other half of the key; of the document, that piece |

How the module keeps the copies of .NET few:

| Class | Does |
|---|---|
| `GzipContentStream`, `GzipWriter` | Give `GZipStream` and `DeflateStream` zeros or noise behind the content: the native memory of both is freed without being cleared |
| `LibraryBuffer` | Has both use a pinned array of the shared pool, and clears it |
| `ParserInput`, `PinnedText` | Pin the text array of `XmlReader` and clear it. Only `PinnedText` may pin memory of a library |
| `AesStream` | Reads into a buffer of its own: `CryptoStream.Read` of a span leaves the content in a shared array |

These tests check this on Linux:

| Test | Shows |
|---|---|
| `KeyMemoryTests` | What stays: searches the memory of a process that opened a database of KDBX 4 or 3.1, merged another version into it, saved it, wrote and read a recovery file, and closed it, with collections forced during each key derivation |
| `DocumentMemoryTests` | What stays of 900 protected values, plain and encrypted, in KDBX 4 and 3.1: after a close, a cancel, a broken document and a damaged block without compression |
| `KeyCopyTests` | What was made: holds the garbage collector back and counts the arrays and strings with a secret, short-lived ones included. It does not see stacks and native memory |
| `GzipEndTests` | What the expansion leaves in native memory after a cancel at the start, in the middle and right before the end, or in a block, after a broken document, after a save that fails or is canceled, and after small contents. Stacks are not searched |

They find no password, no protected value and no whole key after a close, except what the table
above names.

These are strings and are not cleared, because the program shows, sorts and compares
them: names of groups, fields, attachments, icons and the database; notes of groups;
descriptions; tags; auto-type sequences; override URLs; names of custom data;
attributes of unknown elements; values in a wrong form. All fields of an entry, title
and user name included, are `SecretValue`.

`KdbxDatabase.Dispose` clears every `SecretValue`. A database nobody disposes is
cleared when the garbage collector finds it.
