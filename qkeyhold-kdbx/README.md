# qkeyhold-kdbx

Reads KeePass databases (`.kdbx`) of version 3.1, 4.0 and 4.1, changes them in memory
and writes them to a stream as 4.0 or 4.1. It opens and replaces no file itself.
The module references `qkeyhold-core` only. Its reader and writer get Argon2 and the
stream ciphers as `IArgon2` and `IStreamCiphers`, which
[`qkeyhold-crypto`](../qkeyhold-crypto/README.md) implements. Nothing in the program uses
the module yet; [`qkeyhold-tool`](../qkeyhold-tool/README.md) does.

| Namespace | Contents |
|---|---|
| `QKeyhold.Kdbx` | `KdbxReader` and `KdbxWriter`, which implement `IDatabaseReader` and `IDatabaseWriter` of `qkeyhold-core`. `KdbxLimits` |
| `Model` | `KdbxDatabase` and everything a file holds. Other modules read it; only `Editing` changes it |
| `Editing` | `KdbxEditor`: every change of a database. `DatabaseSnapshot`: a copy for the recovery file |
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
2. Make the composite key. No password and no key file is `NoCredentials`, and a
   password with an unpaired surrogate `UnpairedSurrogate`: with U+FFFD in its place,
   different passwords would give the same key.
3. Compare the cost of the key derivation with the caller's limits. Over them,
   `Open` returns `OverLimit` and has spent nothing.
4. Derive the keys.
5. KDBX 4: verify the HMAC of the header. KDBX 3.1: decrypt and compare the start
   bytes.
6. Verify each block, then decrypt (KDBX 4), or decrypt and compare its SHA-256
   (KDBX 3.1). Expand, read the inner header and the document.
7. Read to the last block and the padding.

| Check that fails | Error | Certain |
|---|---|---|
| SHA-256 of a KDBX 4 header; header hash in a KDBX 3.1 document | `DamagedHeader` | Yes |
| HMAC of the KDBX 4 header | `WrongKey` | Unless someone changed the file and its SHA-256 on purpose |
| Start bytes of KDBX 3.1 | `WrongKeyOrDamaged` | The format cannot tell them apart |
| Block | `DamagedContent` | Yes |

KDBX 3.1 has checksums but no authentication: someone without the password can
change such a file, and only luck shows it. A 3.1 document without the header hash is
`InvalidContent`, because a changed header would show nowhere.

## What a file may cost

The values come from a file nobody has authenticated, so each is compared before
memory or time is spent. A value over a limit is refused, never lowered.

`KeyDerivationLimits.Default`, which the caller can replace:

| Limit | Value | Reason |
|---|---|---|
| AES-KDF rounds | 500 million | 28 s on the busy test computer. KeePass 2.62 suggests 600,000 |
| Argon2 memory | 1 GiB | KeePass 2.62 suggests 64 MiB with 2 passes; more endangers a computer with 4 GiB |
| Argon2 memory times passes | 16 GiB | 1 GiB takes 1.7 to 1.9 s of processor time on the test computer, and lanes share it |
| Argon2 lanes | 64 | Each can run on a thread |

`KdbxLimits`, which are fixed:

| Limit | Value | Reason |
|---|---|---|
| Header | 16 MiB, 1,024 fields, 4,096 items for each dictionary | Plugins store little there |
| Content after decompression | 512 MiB | Room for about 480,000 versions of an entry as KeePass writes them, 1.1 KB each |
| Memory of the open database, as `ModelSize` counts it | 1.25 GiB | The worst file found held 1.2 GiB: long texts, which take two bytes for each character, and small entries. It counts the names the XML parser keeps too |
| One block | 256 MiB | Clients write 1 MiB |
| One tag, or one text that becomes a string | 4 MiB | The XML parser holds it whole. Without the limit a file of 46 MB took 6 GiB |
| Depth of the document | 256 | Readers of groups call themselves |
| Elements | 32 million | An entry has about 33, so the content limit ends a normal database first |
| Entries with history, groups, attachments, unknown elements | 1,000,000 each | More than the content limit leaves room for |
| Key file in XML | 64 KiB for the parser | Key files have a few hundred bytes. More is `KeyFileTooLarge`. Other key files have no limit here |

100,000 entries with 3 older versions each open and hold 518 MiB. With 10 they are
1.2 GB of XML and are refused by the content limit.

Measured while writing, on an 8-core desktop computer of 2018 with one round of AES-KDF:

| Database | Time | Memory added |
|---|---|---|
| 100,000 entries, compressed | 1.1 s | 7 MiB |
| Attachment of 100 MiB, random bytes, compressed | 2.6 s | 10 MiB |
| The same, not compressed | 0.4 s | 9 MiB |

The process takes more while it opens a file, because the buffer of a value grows by
doubling and the value is then copied:

| File | Highest while opening | Held after |
|---|---|---|
| 490,000 entries, then one value of 380 MiB: the worst found | 2.2 GiB | 1.1 GiB |
| One value of 500 MiB | 1.6 GiB | 0.5 GiB |
| 94,000 entries with 4 older versions each | 0.7 GiB | 0.6 GiB |

`qkeyhold-crypto` takes at most 16 GiB for Argon2. `Open` refuses more as
`UnsupportedKeyDerivation`, whatever the caller's limits.

`KdbxReader.Open` and `Inspect` take a `CancellationToken` and ask it before each read
of the file. AES-KDF stops within 65,536 rounds, Argon2 within 64 KiB of each lane.
After a cancel or a failure in compressed content, `Open` reads the rest for up to 1 s
(`KdbxLimits.EndTime`) before it returns, to overwrite what the expansion holds. A block
that is being read when the cancel comes is read to its end within the same second.

## The model

- Every text is kept with all its characters, invisible ones included. Clean it with
  `HostText` where it is shown. By the rules of XML, a line end CR LF or CR in the file
  is read as LF; one written as `&#xD;` stays CR.
- A property is null when the file does not have the element.
- An element the model has no place for is kept in `UnknownElements` of its parent,
  with its index among all children, its attributes and what is protected in it. So is a
  second one of a kind that belongs there once, and a value in a wrong form.
- `HeaderHash` in a KDBX 4 document is dropped without a reason: a save must leave it out
  or compute it again.
- `ReadOnlyReasons` says why a save would lose or change something. `KdbxEditor` and
  `KdbxWriter` refuse the database while it is not empty.
- What the model cannot hold and no known client writes is refused as `InvalidContent`: a
  comment, a processing instruction, an encoding other than UTF-8, Base64 with extra
  characters, compressed content that is not one gzip member and nothing else.
- `SecretValue.Read` gives the bytes to a function; `ToBytes` and `ToText` return a copy
  the caller disposes. Any thread may read, and any thread may dispose the database. A
  read that is running sees its whole value, and the clearing follows it. A later read
  throws `ObjectDisposedException`. Neither waits for the other, so the function may
  read more values and dispose the database.

| Reason | Found in the file |
|---|---|
| `NewerVersion` | A minor version above 4.1 |
| `UnknownHeaderItem` | An end field or a dictionary with other content than the format has. A field of KDBX 3.1 in KDBX 4, or the reverse |
| `UnknownInnerHeaderItem` | An attachment with an unknown flag |
| `UnknownContent` | An element the format has, twice, in a wrong place or in a namespace; an unknown attribute of a known element; text between elements; an attribute `Ref` anywhere in an unknown element, because a save numbers the attachments anew and leaves out those no entry has |
| `UnreadableValue` | A number, time, choice or identity in a wrong form |
| `MissingContent` | A group or an entry without its UUID, or an attachment without content |
| `TrailingData` | Bytes behind the end |

Other elements, fields of both headers and dictionary items that the format does not have
are no reason: an edit and a save keep them. A copy or an older version of an item has
them too.

## Changing a database

`KdbxEditor` makes each change as one operation: as a whole, or not at all with an
`EditException`. `Change` gives the caller a draft, and the entry or group takes its
content after the function has returned. A draft used later throws
`InvalidOperationException`. So does a second operation or write at the same time.

| Operation | Effect |
|---|---|
| `AddGroup`, `AddEntry` | New random UUID, times of now |
| `Change` | An entry keeps its old content as a version, unless nothing is different. Then the oldest versions above `HistoryMaxItems` or `HistoryMaxSize` go; no value and -1 are no limit. A version larger than the size limit is not kept |
| `Change` of the database | Name, description, custom data and icons. A removed icon goes from every group, entry and version, and into `DeletedObjects` |
| `Move` | Sets `PreviousParentGroup` and `LocationChanged`. Within the same group only the order changes |
| `Duplicate` | New UUIDs, no history |
| `Recycle` | Moves to the recycle bin, which is created when missing. Returns false, and changes nothing, when the database uses no bin or the item is in it |
| `Restore` | Moves back to the previous group, or to the root group when that is gone, in the bin or in the restored group |
| `Delete`, `EmptyBin` | For good. Each entry and group is added to `DeletedObjects` |
| `RestoreVersion`, `DeleteVersion` | The present content becomes a version first |

- Attachments of the same content share one value.
- A text that is not protected can hold no control character but tab and line ends, and
  not U+FFFE or U+FFFF. `KdbxEditor.IsStorable` tells. A protected value can.
- An edit is refused with `TooDeep` for groups below level 200 or for content nested beyond
  the depth limit, and with `TooLarge` for more memory, longer lists or a higher count of
  groups, entries with versions, attachments, unknown elements or elements than the reader
  takes. An entry that changes counts one version more, unless the history drops one.
- Only the save checks the size of the content. A value that versions or copies share takes
  memory once and is written each time, so `Write` can return `TooLarge` after edits that
  were accepted. The database stays as it is: delete versions or items and save again.
- An edit that fails gives its memory back. Replaced and deleted values stay in memory
  until the database is disposed and count against the memory limit. `Delete`,
  `EmptyBin` and `DeleteVersion` work at that limit too, but only a save and a new
  `Open` make room. They also work at the limits of the counts, and make room there.
- At exactly 32,000,000 elements, removing an icon can add one: the element
  `DeletedObjects` itself, when the file has none yet. A save is then `TooLarge` until an
  entry or a version is deleted.
- `DeletedObjects` holds 1,000,000 notes at most. When it is full, a deletion drops the
  oldest ones, those without a time first, and is never refused. A merge can then bring
  back what a dropped note named. Dropped notes give their memory back, but not that of
  unknown elements in them.
- `SetAutoTypeWindows` replaces the list. A window keeps its unknown elements when one of
  the same title and sequence was there, or else one of the same title.
- The recycle bin is never the root group or one of two groups with the same identity,
  whatever the file says. `Recycle` then creates a new one.
- Custom data and icons get a time of change only when they had one or the database is
  KDBX 4.1, and icons a name only when the caller gives one: both need 4.1.
- An icon is an image nobody has checked. A decoder needs limits of its own.

## Writing a database

`KdbxWriter.Write` takes the database, a stream and a `DerivedKey`: the one `Open`
returned, so that no key derivation runs, or a new one of `DeriveKey` with a new salt.

| Point | What is written |
|---|---|
| Version | 4.0, or 4.1 when the database had it or its content needs it. `Written.NewerContent` names that content: tags of a group, `QualityCheck` off, name or time of an icon, time of a custom data item |
| Version 3.1 | Refused as `OldVersion` until the caller sets `convertsOldVersion`. It becomes 4.0 or 4.1. The key derivation stays unless the caller derives another key. Times change to the form of KDBX 4, attachments move to the inner header, the header hash goes |
| Cipher, compression, cost | As in the header of the database |
| Master seed, start value or nonce, key of the protected values | New for every write, from `RandomNumberGenerator` |
| Protected values | ChaCha20 |
| Attachments | Each content once. One that no entry or version refers to is left out |
| Unknown elements, header fields and dictionary items | As they were read, elements at their place among the others. Known elements go into the order of the schema, so other ones can come to stand before an unknown element |
| Times | Whole seconds. A time as text, the form of KDBX 3.1, can have a fraction in a file of any version. It is dropped without a message |
| `Generator` | `QKeyhold` |

- Only `Written` means a good file. The caller discards the target after every other
  result and every exception. Most hold a part that no program opens, but when only the
  last step failed the file can be whole.
- After `Written`, `Open` takes the file under the same `KdbxLimits`: the writer counts
  content, elements, objects, depth, header and memory as the reader does, and refuses
  the rest as `TooLarge`. Before it replaces a file, `DatabaseSession` still opens the new
  one and compares it by `IOpenDatabase.HasSameContent`. The bytes can come from the cache
  of the system, so that does not prove what the drive holds.
- A new key needs a cost that other programs take: 1 to 2^31 - 2 rounds or passes, and
  Argon2 in the range of its RFC. `DeriveKey` refuses another as
  `UnsupportedKeyDerivation`. `Write` throws `ArgumentException` for a cipher, function,
  key length or salt the format does not have.
- The database can be disposed on another thread meanwhile. The write then ends with
  `Closed` or has every value.
- CR in a text is written as `&#xD;`.

### A copy for the recovery file

`KdbxDatabase.Snapshot` copies the database in memory, so that the copy can be written during
later edits and during a save.

- The copy shares the protected values, which never change. Disposing the original clears them
  for both; a write of the copy then ends with `Closed`. Disposing the copy clears its note only.
- It returns null while an edit runs. An edit that starts during the copy waits for it: 0.9 to
  1.2 s with 100,000 entries of 3 versions each, on a desktop computer of 2018.
- The note of the caller is one item of custom data, `QKeyhold.Recovery`, with a time, which
  makes the file KDBX 4.1. Before the text stand three digits: whether the database had custom
  data, and its version. `TakeNote` removes the item and restores both, so a recovered KDBX 3.1
  database is still converted only with consent. Items that another program added stay.
- `KdbxReader.Fits` tells from the header, and with KDBX 3.1 from the first block, whether a file
  opens with a derived key.
- `Freeze` ends all edits for good. Reads, copies and writes go on.

## Where a secret can outlive its buffer

`SecretText`, `SecretBytes`, `SecretBuffer` and `SecretPool` hold pinned arrays and
clear them. The places below keep a copy that nothing here can clear. It stays until
the memory is used again. The garbage collector can also move such an array and leave
the old bytes, so the number of copies has no bound.

| Place | Keeps | Gives away |
|---|---|---|
| `XmlReader`, when a name, a character reference or the blanks in a tag are longer than 4,096 characters | The start of that text and nothing in front of it, when a collection moved the longer array before it was held | No value. No known program writes such a text |
| `XmlReader`, for an XML key file that names another encoding than UTF-8 or is broken | The text of the file | The key file |
| `GZipStream`, when `Open` ends early and the rest of the content is damaged, too large for 1 s or the limit, or cannot be read | The last 32 KiB of the content, in native memory. Zeros follow as far as the expansion takes them | What is in that part. In KDBX 4 the start of the content has the key of the protected values |
| `Aes`, `HMACSHA256`, `IncrementalHash` of .NET | Keys in native memory. .NET clears them on `Dispose` | Nothing after that |
| `KdbxHeader`, the inner key of KDBX 3.1 | The key of the protected values, which that format stores unencrypted | Every protected value whose encrypted form is known |
| What [`qkeyhold-crypto`](../qkeyhold-crypto/README.md) lists | Parts of single blocks, registers | See there |
| The stack, where the compiler keeps registers | Seen in 2 of 24 runs with a key file: half of its key | Nothing without the other half |

`GZipStream` and `DeflateStream` free their native memory without clearing it, and give
back their array for compressed data, 8 KiB from the shared pool, as it is.
`GzipContentStream` and `GzipWriter` therefore give them zeros or noise behind the
content, which write over both. After a cancel or a failure `GzipContentStream.Dispose`
reads the rest first. `ParserInput` gets the array of `XmlReader`, which the parser
hands to its `TextReader`, while it is still empty. `PinnedText` holds it in place, clears
it and then lets it go. It is the only class that may pin memory of a library.
`GzipBuffers` holds arrays that all attachments of a document share. `LibraryBuffer` puts
a pinned array into the pool for `GZipStream` and `DeflateStream` and clears it. `AesStream` reads into a buffer of its own,
because `CryptoStream.Read` of a span borrows a shared array and returns it with the
content.

These tests check this on Linux:

| Test | Shows |
|---|---|
| `KeyMemoryTests` | What stays: searches the memory of a process that opened a database of KDBX 4 or 3.1, saved it, wrote and read a recovery file, and closed it, with collections forced during each key derivation |
| `DocumentMemoryTests` | What stays of 900 protected values, plain and encrypted, in KDBX 4 and 3.1: after a close, a cancel, a broken document and a damaged block without compression |
| `KeyCopyTests` | What was made: holds the garbage collector back and counts the arrays and strings with a secret, short-lived ones included. It does not see stacks and native memory |
| `GzipEndTests` | What the expansion leaves in native memory after a cancel at the start, in the middle and right before the end, or in a block, after a broken document, after a save that fails or is canceled, and after small contents |

Found with mock databases of KDBX 4 and 3.1, a password and a key file:

| Searched | Stays | Arrays and strings made |
|---|---|---|
| Password as UTF-8 and UTF-16, its hash, the composite key, the first hash of Argon2 | Nothing | 0 |
| Derived key, keys of the content and the HMAC; in KDBX 4 the key of the protected values | Nothing | 0 |
| Protected values, the start and the end of the compressed content | Nothing | 0 |
| The key in a key file | Not whole; half of it on a stack, rarely | 0 |
| Text of an XML key file in UTF-8 | Nothing | 0 |
| Titles, in a search by hand | Nothing: 0 of 300, 6 runs | Not counted |

`DocumentMemoryTests` was also run by hand, with XML key files added. Another thread did
nothing, allocated memory or forced collections without a pause, 260 cases each. No
protected value and no key was found. Without the pin, something was found in 0 of 40,
12 of 100 and 9 of 40 cases.

These are strings and are not cleared, because the program shows, sorts and compares
them: names of groups, fields, attachments, icons and the database; notes of groups;
descriptions; tags; auto-type sequences; override URLs; names of custom data;
attributes of unknown elements; values in a wrong form. All fields of an entry, title
and user name included, are `SecretValue`.

`KdbxDatabase.Dispose` clears every `SecretValue`. A database nobody disposes is
cleared when the garbage collector finds it.
