# qkeyhold-kdbx

Reads KeePass databases (`.kdbx`) of version 3.1, 4.0 and 4.1. It cannot write one.
The module references `qkeyhold-core` and BouncyCastle, and nothing in the program
uses it yet; [`qkeyhold-tool`](../qkeyhold-tool/README.md) does.

| Namespace | Contents |
|---|---|
| `QKeyhold.Kdbx` | `KdbxReader`, the only public way in: it implements `IDatabaseReader` of `qkeyhold-core`. `KdbxLimits` |
| `Model` | `KdbxDatabase` and everything a file holds |
| `Format` | Header, dictionaries, key derivation settings, inner header |
| `Crypto` | Composite key, key files, AES-KDF, Argon2, keys of the file, ChaCha20, Salsa20 |
| `IO` | Block checks, decryption, the count of expanded bytes, `SecretBuffer` |
| `Memory` | `SecretPool`: the values of an open database |
| `Xml` | The document, read once from start to end |

Documents:

| Document | Covers |
|---|---|
| [`docs/format.md`](docs/format.md) | What the published format leaves open, and how each gap was settled |
| [`docs/fixtures.md`](docs/fixtures.md) | The databases of the tests: client, version, settings, mock password |

## Opening a database

1. Read the header. KDBX 4: compare its SHA-256.
2. Compare the cost of the key derivation with the caller's limits. Over them,
   `Open` returns `OverLimit` and has spent nothing.
3. Derive the keys.
4. KDBX 4: verify the HMAC of the header. KDBX 3.1: decrypt and compare the start
   bytes.
5. Verify each block, then decrypt (KDBX 4), or decrypt and compare its SHA-256
   (KDBX 3.1). Expand, read the inner header and the document.
6. Read to the last block and the padding.

| Check that fails | Error | Certain |
|---|---|---|
| SHA-256 of a KDBX 4 header; header hash in a KDBX 3.1 document | `DamagedHeader` | Yes |
| HMAC of the KDBX 4 header | `WrongKey` | Unless someone changed the file and its SHA-256 on purpose |
| Start bytes of KDBX 3.1 | `WrongKeyOrDamaged` | The format cannot tell them apart |
| Block | `DamagedContent` | Yes |

KDBX 3.1 has checksums but no authentication: someone without the password can
change such a file, and only luck shows it.

## What a file may cost

The values come from a file nobody has authenticated, so each is compared before
memory or time is spent. A value over a limit is refused, never lowered.

`KeyDerivationLimits.Default`, which the caller can replace:

| Limit | Value | Reason |
|---|---|---|
| AES-KDF rounds | 500 million | 28 s on the busy test computer. KeePass 2.62 suggests 600,000 |
| Argon2 memory | 1 GiB | KeePass 2.62 suggests 64 MiB with 2 passes; more endangers a computer with 4 GiB |
| Argon2 memory times passes | 16 GiB | 14 to 43 s on the busy test computer, by the number of lanes |
| Argon2 lanes | 64 | Each is a task |

`KdbxLimits`, which are fixed:

| Limit | Value | Reason |
|---|---|---|
| Header | 16 MiB, 4,096 items for each dictionary | Plugins store little there |
| Content after decompression | 512 MiB | A single value of this size took almost three times as much memory |
| One block | 256 MiB | Clients write 1 MiB |
| One tag, or one text that becomes a string | 4 MiB | The XML parser holds it whole. Without the limit a file of 46 MB took 6 GiB |
| Depth of the document | 256 | Readers of groups call themselves |
| Elements | 10 million | About 300,000 entries |
| Entries with history, groups, attachments, unknown elements | 500,000 each | A database of 100,000 entries without history took 210 MB |

`KdbxReader.Open` takes a `CancellationToken`. AES-KDF stops within 65,536 rounds,
Argon2 with two lanes or more at the next quarter of a pass. BouncyCastle cannot be
stopped in Argon2 with one lane: that call runs to its end, and the result is dropped.

## The model

- Every text is kept as the file has it, invisible characters included. Clean it with
  `HostText` where it is shown.
- A property is null when the file does not have the element.
- An element the model has no place for is kept in `UnknownElements` of its parent,
  with its index among all children. So is a second one of a kind that belongs there
  once, and a value in a wrong form.
- `ReadOnlyReasons` says why a save could lose something. A save must refuse while it
  is not empty.

## Where a secret can outlive its buffer

`SecretText`, `SecretBytes`, `SecretBuffer` and `SecretPool` hold pinned arrays and
clear them. The places below keep a copy that nothing here can clear. It stays until
the garbage collector reuses the memory.

| Place | Keeps |
|---|---|
| BouncyCastle, Argon2 | The first hash of the composite key and the state of its Blake2b. The memory blocks are cleared after a normal end, not after a cancel |
| BouncyCastle, `KeyParameter` | The key of the ChaCha20 or Salsa20 stream |
| `Aes`, `HMACSHA256`, `IncrementalHash` of .NET | Keys in native memory; .NET clears them on `Dispose` |
| `CryptoStream`, `GZipStream` | A few KiB of decrypted content |
| `XmlReader` | Its text buffers: every value that is not protected, and protected ones as Base64 of the encrypted bytes |
| `KdbxHeader`, the inner key of KDBX 3.1 | The key of the protected values, which that format stores unencrypted |

These are strings and are not cleared, because the program shows, sorts and compares
them: names of groups, fields, attachments, icons and the database; notes of groups;
descriptions; tags; auto-type sequences; override URLs; names of custom data;
attributes of unknown elements; values in a wrong form. All fields of an entry, title
and user name included, are `SecretValue`.

`KdbxDatabase.Dispose` clears every `SecretValue`. A database nobody disposes is
cleared when the garbage collector finds it.
