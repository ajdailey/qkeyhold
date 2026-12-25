# Gaps in the published format

The reader and the writer are written from the documentation on keepass.info (the pages on KDBX 4,
4.1, key files and the XML schema) and the RFCs. It leaves out the points below. Each was settled
by an experiment with files of KeePass 2.47, KeePass 2.62 and KeePassXC 2.7.6, or is
marked as not seen. The facts on KeeWeb and KeePassDX come from a reviewer who saw
the behavior in their public source; no code was taken, and no real file of either was
tried. No other source code of a KeePass program was read.

## Header

| Point | Found |
|---|---|
| Size of a field in KDBX 3.1 | 2 bytes; 4 bytes in KDBX 4 |
| Fields of KDBX 3.1 only | 5: seed of AES-KDF. 6: rounds, 8 bytes. 8: key of the protected values. 9: start bytes. 10: inner cipher, 4 bytes, 2 is Salsa20 |
| Field 1 | Never seen. Kept as unknown |
| Fields 5, 6, 8, 9 and 10 in KDBX 4 | KeePassXC refuses the file. KeePass opens it with 8, 9 and 10. Behind field 11 it calls the key invalid with 5, and with 6 when the rounds differ from those in 11. With 6 of a wrong length it fails at any place. The database opens for reading only |
| Older signatures | `65 FB 4B B5` (KeePass 1) and `66 FB 4B B5` (test versions of 2) are taken from public lists of file types; no such file was tried |
| Cost of the key derivation | KeePassXC refuses 0 rounds and more than 2^31 - 2, and both clients refuse 0 passes. KeePass takes 0 rounds, and passes to 2^32 - 1. Both take 257 lanes. The reader takes 0 rounds, a new key does not |
| A newer minor version of 4 | Opens for reading only. Not seen |
| Last field | Empty, or CR LF twice. KeeWeb writes `00 D0 AD 0A`; the value has no meaning. With other data the database opens for reading only. Not seen |
| An unknown item in the key derivation | Refused: it would change the key, and the message would be about a wrong password |
| Argon2 memory of 2 GiB or more | The published maximum is 0x7FFFFFFF bytes. Clients allow more, so the range here is that of RFC 9106, 2^32 - 1 KiB, and the limits of the caller decide. Above 16 GiB, the most BouncyCastle takes, the error is `UnsupportedKeyDerivation` |
| Argon2 memory below 8 KiB for each lane | Refused: RFC 9106 forbids it, and BouncyCastle would take more memory than the file says |

## Keys and blocks

| Point | Found |
|---|---|
| Result of AES-KDF | SHA-256 of both encrypted halves |
| Key of the cipher in KDBX 3.1 | SHA-256 of master seed and derived key |
| Block of KDBX 3.1 | Number (4 bytes), SHA-256, size (4 bytes), data. The last has size 0 and zeros for the hash |
| `HeaderHash` in the document | KDBX 3.1: SHA-256 of the header from the signature through the end field. Refused without it: KeePass 2.47, KeePassXC 2.7.6 and pykeepass 4.2.0 write it |
| `HeaderHash` in KDBX 4 | KeePassDX writes it in every version. Taken as known and not compared: the HMAC has proven the header, and a stale hash would only lock the user out |
| Argon2 memory that is no multiple of 1 KiB | KeePass rounds down |

## Document

| Point | Found |
|---|---|
| Encoding | UTF-8, with or without a byte order mark. Another one, or its name in the declaration, is refused. Not seen |
| Element of the format in a namespace | KeePassXC reads it as the known element. KeePass does so for a default namespace, not for a prefix. Kept as unknown, and the database opens for reading only |
| `Ref` in an unknown element | Both clients ignore it. The number would be wrong after a save, so the database opens for reading only |
| Comments, processing instructions | Refused: the model has no place for them. Not seen |
| Base64 | Blanks are allowed. Extra or missing characters are refused; the XML parser of .NET drops them. Not seen |
| Key stream | One for the document. Protected attachments of KDBX 3.1 in `Meta` use it before the entries |
| Attachment of KDBX 3.1 | `Compressed="True"` is gzip inside the Base64. KeePassXC marks an empty one too |
| Compressed data | One gzip member with a header of 10 bytes and no name or comment. Checksum and length are compared, and bytes behind them are refused; .NET ignores both kinds of damage. Other forms not seen |
| Last field of the inner header | Empty. Refused with data. Not seen |
| Tags | KeePass separates them by `;`, KeePassXC by `,` |
| Truth values | `True`, `False`, and in some places `null` and small letters |
| Times | Base64 in KDBX 4, ISO 8601 in 3.1. Both are read in every version |
| `_LAST_MODIFIED` in custom data | Written by KeePassXC |
| `Protected` with another value, or on an element that never has it | Refused: every later value would decrypt wrong. Not seen |

## What the clients do with our files

Seen with KeePass 2.62 on Mono and KeePassXC 2.7.6. The first row, the fields added,
the icon and the mark of attachments were also seen with files that KeePass wrote.

| Point | KeePass | KeePassXC |
|---|---|---|
| Text of blanks alone, not protected | Read as empty | Kept |
| CR in a text that is not protected | Read; saved as LF | Read; saved as LF |
| U+007F to U+009F without U+0085, not protected | Kept | Dropped when it saves |
| `PreviousParentGroup` in KDBX 4.0 | Read; not saved | Read and saved, still as 4.0 |
| Raises 4.0 to 4.1 | Tags of a group, `QualityCheck` off, name or time of an icon, time of custom data of the database | Not tried |
| `QualityCheck` off in the history | Dropped in 4.0 | Not tried |
| Time of custom data of an entry or group | Not read, not saved | Not read, not saved |
| Custom data of the database without a time | Kept | Gets the present time |
| Missing change times in `Meta` | Takes the present time | Takes the present time |
| Missing `Title`, `UserName`, `Password`, `URL`, `Notes` | Left missing | Added empty |
| Standard icon beside a custom one | Kept | Set to 0 |
| Attachment that is not protected | Kept | Marked as protected when it saves |
| Unknown elements, header fields and fields of the inner header | Ignored; gone after a save | Ignored; gone after a save |
| Protected value in an unknown element | Ignored | Every protected value behind it, passwords included, is read wrong, and a save keeps the wrong ones. The file opens without a message |
| Save with ChaCha20 when the document KeePassXC writes is a multiple of 1,024 bytes long, compressed or not | Works | Fails with "Cannot process 0 length data"; the old file stays |

The row on ChaCha20 is known from the public source of KeePassXC and from runs, also with a
file that KeePass wrote; no code was taken. A second save with other content works.

A save here can cause that misreading. Known elements are written in the order of the
schema, so a protected value in an unknown element can come to stand before a password it
stood behind. KeePassXC 2.7.6 then reads that password wrong, also in a file it read
right before the save. KeePass 2.62 reads both files right, and so does this program.
Such an element makes no reason to read only, and the program shows no message.

The writer raises 4.0 to 4.1 for `QualityCheck` in the history and for times of all custom
data too, so that nothing of 4.1 stands in a 4.0 file but `PreviousParentGroup`.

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
