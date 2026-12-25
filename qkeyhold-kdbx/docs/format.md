# Gaps in the published format

The reader is written from the documentation on keepass.info (the pages on KDBX 4,
4.1, key files and the XML schema) and the RFCs. It leaves out the points below. Each was settled
by an experiment with files of KeePass 2.47, KeePass 2.62 and KeePassXC 2.7.6, or is
marked as not seen. No source code of a KeePass program was read.

## Header

| Point | Found |
|---|---|
| Size of a field in KDBX 3.1 | 2 bytes; 4 bytes in KDBX 4 |
| Fields of KDBX 3.1 only | 5: seed of AES-KDF. 6: rounds, 8 bytes. 8: key of the protected values. 9: start bytes. 10: inner cipher, 4 bytes, 2 is Salsa20 |
| Field 1 | Never seen. Kept as unknown |
| Older signatures | `65 FB 4B B5` (KeePass 1) and `66 FB 4B B5` (test versions of 2) are taken from public lists of file types; no such file was tried |
| A newer minor version of 4 | Opens for reading only. Not seen |
| An unknown item in the key derivation | Refused: it would change the key, and the message would be about a wrong password |
| Argon2 memory below 8 KiB for each lane | Refused: RFC 9106 forbids it, and BouncyCastle would take more memory than the file says |

## Keys and blocks

| Point | Found |
|---|---|
| Result of AES-KDF | SHA-256 of both encrypted halves |
| Key of the cipher in KDBX 3.1 | SHA-256 of master seed and derived key |
| Block of KDBX 3.1 | Number (4 bytes), SHA-256, size (4 bytes), data. The last has size 0 and zeros for the hash |
| `HeaderHash` in the document | KDBX 3.1: SHA-256 of the header from the signature through the end field. Without it the database opens for reading only |
| Argon2 memory that is no multiple of 1 KiB | KeePass rounds down |

## Document

| Point | Found |
|---|---|
| Key stream | One for the document. Protected attachments of KDBX 3.1 in `Meta` use it before the entries |
| Attachment of KDBX 3.1 | `Compressed="True"` is gzip inside the Base64. KeePassXC marks an empty one too |
| End of compressed data | .NET reports no error when it is missing. For an attachment the length at the end is compared; the document must end by itself |
| Tags | KeePass separates them by `;`, KeePassXC by `,` |
| Truth values | `True`, `False`, and in some places `null` and small letters |
| Times | Base64 in KDBX 4, ISO 8601 in 3.1. Both are read in every version |
| `_LAST_MODIFIED` in custom data | Written by KeePassXC |
| `Protected` with another value, or on an element that never has it | Refused: every later value would decrypt wrong. Not seen |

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
| XML with a document type | Key (2.47: hash) | Another key | Hash: a document type is never read |
