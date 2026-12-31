# Test databases

`test/data/` holds databases that real clients wrote, with mock content only.
`FixtureTests` reads each and fails when a file has no test.

| Client | Version | Wrote |
|---|---|---|
| KeePass | 2.62 | Every `keepass-` file of version 4.0 and 4.1 |
| KeePass | 2.47 | Every `keepass-31-` file. KeePass 2.62 saves a 3.1 database as 4.0 |
| KeePassKit | 3.3.1, the engine of MacPass 0.8.2 | Every `keepasskit-` file: `keepasskit-new.kdbx`, and three KeePass files that it opened and saved |
| KeePassXC | 2.7.6 | `keepassxc-new.kdbx`, and every other `keepassxc-` file: a copy of the KeePass file with a group, an entry, its history and an attachment added |

KeePass and KeePassXC ran on Ubuntu 24.04 in a container without a network, KeePassKit on macOS 27.3.1.

## The matrix

The name is `<client>-<version>-<cipher>-<key derivation>-<credentials>.kdbx`.

| Part | Values |
|---|---|
| Version | `31`, `40`, `41` |
| Cipher | `aes` (AES-256), `chacha` (ChaCha20). 3.1 has `aes` only |
| Key derivation | `aeskdf` (5,003 rounds), `argon2d`, `argon2id` (256 KiB, 2 passes, 2 lanes, version 0x13). 3.1 has `aeskdf` only |
| Credentials | `password`: `mock-password`. `keyfile`: `key-xml2.keyx`. `both`: both |

Every combination is there for KeePass and KeePassXC, 78 files, all compressed.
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
| `keepasskit-new.kdbx` | A new database of KeePassKit, KDBX 3.1. `MasterKeyChanged` is empty |
| `keepasskit-31-aes-aeskdf-password.kdbx`, `keepasskit-40-aes-argon2d-password.kdbx`, `keepasskit-41-aes-argon2id-password.kdbx` | The `keepass-` file of the same name after one save. `PreviousParentGroup` of every group is empty, and everything was moved at the second of the opening |

## Files of this program

None is in the repository. The writer was checked with every file above, written again, and with new and
edited databases in every combination of version (4.0, 4.1), cipher, key derivation, compression and
credentials:

- A program that shares no code with this one checks every checksum and reads the same content.
- KeePass 2.62 opens each file with the same content and saves it, and this program reads the result.
- KeePassXC 2.7.6 opens each file, adds a group and saves it, and this program reads the result. Two
  kinds of files come back with other content: with control characters, and with a protected value in
  an unknown element.

[`format.md`](format.md#what-the-clients-do-with-our-files) lists what both clients change in every
file.

## Content

`MockContent` in the tests is the full list: groups in four levels, an empty group, a
recycle bin, 14 fields with blanks, line ends, Unicode and invisible characters,
values that are empty, a history, attachments that share content, tags, a custom icon,
auto-type and a deleted object. KDBX 4 adds custom data, and 4.1 its new elements.
