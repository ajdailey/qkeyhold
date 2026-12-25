# Test databases

`test/data/` holds databases that real programs wrote, with mock content only.
`FixtureTests` reads each and fails when a file has no test.

| Program | Version | Wrote |
|---|---|---|
| KeePass | 2.62 | Every `keepass-` file of version 4.0 and 4.1 |
| KeePass | 2.47 | Every `keepass-31-` file. KeePass 2.62 saves a 3.1 database as 4.0 |
| KeePassXC | 2.7.6 | Every `keepassxc-` file: a copy of the KeePass file with a group, an entry, its history and an attachment added |

Both ran on Ubuntu 24.04 in a container without a network.

## The matrix

The name is `<program>-<version>-<cipher>-<key derivation>-<credentials>.kdbx`.

| Part | Values |
|---|---|
| Version | `31`, `40`, `41` |
| Cipher | `aes` (AES-256), `chacha` (ChaCha20). 3.1 has `aes` only |
| Key derivation | `aeskdf` (5,003 rounds), `argon2d`, `argon2id` (256 KiB, 2 passes, 2 lanes, version 0x13). 3.1 has `aeskdf` only |
| Credentials | `password`: `mock-password`. `keyfile`: `key-xml2.keyx`. `both`: both |

Every combination is there for both programs, 78 files, all compressed.
`keepass-<version>-<cipher>-<key derivation>-plain.kdbx` are five files without
compression, one for each version and cipher, with `mock-password`.

## Other files

The password is `mock-password` unless the table says otherwise. The settings are KDBX
4.0 and AES-256.

| File | Shows |
|---|---|
| `keepass-argon2d-v10.kdbx`, `keepass-argon2id-v10.kdbx` | Argon2 version 0x10 |
| `keepass-argon2d-odd-lanes3.kdbx` | 267,144 bytes of memory, no multiple of 1 KiB, and 3 lanes |
| `keepass-key-raw.key.kdbx` | Key file of 32 bytes, `key-raw.key`, no password |
| `keepass-key-hex.key.kdbx` | Key file of 64 hexadecimal digits, `key-hex.key`, no password |
| `keepass-key-xml1.key.kdbx` | Key file in XML 1.00, `key-xml1.key`, no password |
| `keepass-key-hashed.txt.kdbx` | Any other file, `key-hashed.txt`, no password |
| `keepass-unicode-password.kdbx` | Password `mock-p`, U+00E4, U+5BC6, U+1F600 |
| `keepass-empty-password.kdbx` | Password of no characters |
| `keepassxc-new.kdbx` | A new database of KeePassXC, KDBX 3.1 |

## Files of this program

None is in the repository. The writer was checked with 174 of them:

- Every file above, opened and written again.
- New databases, edited with every operation of `KdbxEditor`, in every combination of
  version (4.0, 4.1), cipher, key derivation, compression and credentials.
- One database with every character the format can store.
- Four databases of KeePass with unknown content added: a field in both headers, and
  elements with attributes, children and text first and in the middle of others. Two of
  them have a protected value in it. Each was written again unchanged and after edits.

| Check | Result |
|---|---|
| A program that shares no code with this one checks every checksum and reads the same content | 174 of 174 |
| The same program finds every unknown part at its old place, with its attributes and protected text | 8 of 8 |
| KeePass 2.62 opens each file and holds the same content | 174 of 174 |
| KeePass saves the file and this program reads the same content | 174 of 174 |
| KeePassXC 2.7.6 opens each file and exports the same content | 174 opened, 169 the same |
| KeePassXC adds a group and saves, and this program reads the same content | 169 of 174 |

- The same five files differ in both rows on KeePassXC. The file of all characters lacks
  U+007F to U+009F without U+0085. The four with a protected value in an unknown element
  have wrong protected values, also in the file they were made from.
- Neither client keeps unknown content when it saves.

"The same" allows for what the two programs do to every file, as
[`format.md`](format.md#what-the-clients-do-with-our-files) lists. An export of KeePassXC
has no attachments; the files it saved do.

## Content

`MockContent` in the tests is the full list: groups in four levels, an empty group, a
recycle bin, 14 fields with blanks, line ends, Unicode and invisible characters,
values that are empty, a history, attachments that share content, tags, a custom icon,
auto-type and a deleted object. KDBX 4 adds custom data, and 4.1 its new elements.
