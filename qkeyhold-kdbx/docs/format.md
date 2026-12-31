# Gaps in the published format

The reader and the writer are written from the documentation on keepass.info (the pages on KDBX 4,
4.1, key files and the XML schema) and the RFCs. They leave out the points below. Each was settled
by an experiment with files of KeePass 2.47, KeePass 2.62, KeePassXC 2.7.6 and KeePassKit 3.3.1, the
engine of MacPass 0.8.2, or is marked as not seen. The facts on KeeWeb and KeePassDX, and the cause of
the ChaCha20 failure of KeePassXC, come from their public source. No code was taken.

## Header

| Point | Found |
|---|---|
| Size of a field in KDBX 3.1 | 2 bytes; 4 bytes in KDBX 4 |
| Fields of KDBX 3.1 only | 5: seed of AES-KDF. 6: rounds, 8 bytes. 8: key of the protected values. 9: start bytes. 10: inner cipher, 4 bytes, 2 is Salsa20 |
| Fields 5, 6, 8, 9 and 10 in KDBX 4 | KeePassXC refuses the file, and KeePass can derive another key. The database opens for reading only |
| Older signatures | `65 FB 4B B5` (KeePass 1) and `66 FB 4B B5` (test versions of 2) are `OlderFormat`. Not tried with a file |
| Cost of the key derivation | KeePassXC refuses 0 rounds and more than 2^31 - 2, and both clients refuse 0 passes. The reader takes 0 rounds, a new key does not |
| A newer minor version of 4 | Opens for reading only. Not seen |
| Last field | Empty, CR LF twice, or `00 D0 AD 0A` as KeeWeb writes it. With other data the database opens for reading only. Not seen |
| An unknown item in the key derivation | Refused: it would change the key, and the message would be about a wrong password |
| Argon2 memory of 2 GiB or more | The published maximum is 0x7FFFFFFF bytes, and clients allow more. The limits of the caller decide, up to the 16 GiB of `qkeyhold-crypto` |
| Argon2 memory below 8 KiB for each lane | Refused: RFC 9106 forbids it |

## Keys and blocks

| Point | Found |
|---|---|
| Result of AES-KDF | SHA-256 of both encrypted halves |
| Key of the cipher in KDBX 3.1 | SHA-256 of master seed and derived key |
| Block of KDBX 3.1 | Number (4 bytes), SHA-256, size (4 bytes), data. The last has size 0 and zeros for the hash |
| `HeaderHash` in the document | KDBX 3.1: SHA-256 of the header from the signature through the end field. A document without it is refused: every known client writes it, and a changed header would show nowhere |
| `HeaderHash` in KDBX 4 | KeePassDX writes it. Not compared, because the HMAC has proven the header, and dropped by a save |
| Argon2 memory that is no multiple of 1 KiB | KeePass rounds down |

## Document

| Point | Found |
|---|---|
| Encoding | UTF-8, with or without a byte order mark. Another one, or its name in the declaration, is refused. Not seen |
| Element of the format in a namespace | Clients differ. Kept as unknown, and the database opens for reading only |
| `Ref` in an unknown element | The number would be wrong after a save, so the database opens for reading only |
| Comments, processing instructions | Refused: the model has no place for them. Not seen |
| Base64 | Blanks are allowed. Extra or missing characters are refused; the XML parser of .NET drops them. Not seen |
| Key stream | One for the document. Protected attachments of KDBX 3.1 in `Meta` use it before the entries |
| Attachment of KDBX 3.1 | `Compressed="True"` is gzip inside the Base64 |
| Compressed data | One gzip member with a header of 10 bytes and no name or comment. Checksum and length are compared, and bytes behind them are refused. Other forms not seen |
| Last field of the inner header | Empty. Refused with data. Not seen |
| Tags | KeePass separates them by `;`, KeePassXC by `,` |
| Truth values | `True`, `False`, and in some places `null` and small letters |
| Times | Base64 in KDBX 4, ISO 8601 in 3.1. Both are read in every version |
| Empty `PreviousParentGroup` or `MasterKeyChanged` | Written by KeePassKit when there is no value. Read as none, and not written again. Any other number, time, choice or UUID without a text opens the database for reading only |
| `PreviousParentGroup` that names no group | KeePassKit writes such values. The entry or group counts as one without a group before |
| `_LAST_MODIFIED` in custom data | Written by KeePassXC |
| `Protected` with another value, or on an element that never has it | Refused: every later value would decrypt wrong. Not seen |

## What the clients do with our files

Seen with KeePass 2.62 and KeePassXC 2.7.6:

- Both ignore unknown elements, header fields and fields of the inner header, and a save by either
  drops them.
- KeePassXC reads every protected value wrong that stands behind a protected value in an unknown
  element, passwords included, and a save keeps the wrong ones. A save here can move a known element
  behind such an element, because known elements are written in the order of the schema.
- KeePassXC cannot save some databases with ChaCha20: "Cannot process 0 length data". The old file
  stays, and a save with other content works.
- In a text that is not protected, KeePass reads blanks alone as empty, and both save CR as LF.
- When KeePassXC saves, it drops the control characters U+007F to U+009F without U+0085, adds missing
  standard fields as empty ones and marks every attachment as protected.
- Neither reads the time of custom data of an entry or group.

Seen with KeePassKit 3.3.1:

- When it opens a file, it sets `LocationChanged` of every entry, and of every group but the root group, to
  that second, and in KDBX 4 `SettingsChanged`. The next save writes these times.
- A save drops unknown elements and the `PreviousParentGroup` of entries.
- A save can lower the version: 4.1 to 4.0, or a small file with AES-KDF to 3.1.

The writer raises 4.0 to 4.1 for `QualityCheck` in the history and for times of all custom
data too, so that nothing of 4.1 stands in a 4.0 file but `PreviousParentGroup`.

## Merges by the clients

KeePass and KeePassXC also take the entry changed last as a whole and keep the other version in the history.
Both open the results of this program; KeePass cuts long histories to the limits when it saves.

## Key files

"Hash" is the SHA-256 of the whole file. "Another key" means that the program took the
file and could not open the database KeePass had made with it.

| File | KeePass 2.62 | KeePassXC 2.7.6 | Here |
|---|---|---|---|
| 32 bytes; 64 hexadecimal digits in either case | Key | Key | Key |
| Digits with a line end, a byte order mark or 63 of them | Hash | Hash | Hash |
| Empty file | Hash | Refused | Hash |
| XML 1.0, 1.00 (Base64), 2.0 (hexadecimal), blanks inside | Key | Key | Key |
| XML 2.1 | Key | Refused | Key |
| XML 2.0 without `Hash` | Key | Refused | Key |
| XML with a wrong `Hash`, a bad key or no version | Refused | Refused | Refused |
| XML without a key | Refused | Another key | Refused |
| XML 1.0 with a key of 16 bytes | Key as it is | Another key | Key as it is |
| XML with another root element | Hash | Hash | Hash |
| XML that is not well-formed | Hash | Refused | Hash |
| XML larger than 64 KiB | Not tried | Not tried | Refused when the root element is `KeyFile` or comes later; otherwise hash |
| XML with a document type | Key (2.47: hash) | Another key | Hash: a document type is never read |
