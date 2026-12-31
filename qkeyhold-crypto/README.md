# qkeyhold-crypto

Argon2, ChaCha20 and Salsa20, written from their published specifications so that every
buffer with key data can be cleared. The module references `qkeyhold-core` only.
[`qkeyhold-kdbx`](../qkeyhold-kdbx/README.md) uses it through
interfaces in `qkeyhold-core`.

AES, SHA-2, HMAC and random numbers come from .NET. No other module holds cryptography of
its own; an [architecture rule](../qkeyhold-launcher/docs/architecture-rules.md) checks that.

| Class | Interface in `QKeyhold.Core.Cryptography` | Specification |
|---|---|---|
| `Argon2` | `IArgon2` | RFC 9106: Argon2d, Argon2i, Argon2id, versions 0x10 and 0x13. BLAKE2b of RFC 7693 inside |
| `StreamCiphers` | `IStreamCiphers`, which starts an `IStreamCipher` | RFC 8439: ChaCha20 with a 32-bit block number from 0. Salsa20/20 of D. J. Bernstein |

Every other type is internal.

## Limits

| Value | Range |
|---|---|
| Memory | 8 KiB for each lane, up to 16 GiB in all |
| Passes | 1 to 2^32 - 1 |
| Lanes | 1 to 2^24 - 1; 16 GiB have room for 2^21 |
| Tag | 4 bytes to 1 MiB |
| Password, salt | Any length a span has, an empty one included. RFC 9106 recommends a salt of 16 bytes; the caller checks the length |
| ChaCha20 | 256 GiB for one key and nonce. `Process` refuses more and changes nothing |

- `Argon2.Supports` tells whether a cost is in range. `Derive` throws `ArgumentException` for
  another one.
- Set lower limits first for a cost from a file. `Derive` throws `OutOfMemoryException` when .NET
  cannot get the memory, but Linux can grant memory it does not have and then end the program.
- The code expects a processor that stores the lowest byte first, as all targets do.

## Threads

- `Argon2.Derive` blocks: call it through `Workers`. The calling thread and helper threads of the
  pool fill the lanes: one thread for each lane, up to the number of processors.
- After `Derive` has returned or thrown, no helper uses its memory.
- After a cancel during the last blocks `Derive` still returns the tag, which the caller disposes.
- Keep the password unchanged until `Derive` has ended. If it is cleared during the call, `Derive`
  returns the tag of zeros without an error. Pass a `Copy` of a `SecretBytes` that another thread
  can dispose.
- A stream can be disposed on another thread while it runs. The running `Process` then sets all bytes
  of its call to zero and throws `ObjectDisposedException`.

## Speed

Each algorithm has a form with plain numbers and one with vectors of 128 bits; Argon2 and
ChaCha20 also one of 256 bits. `VectorForms.Best` chooses the fastest one of the
processor. All give the same result, and the tests run all of them on every processor.

### Native build

A native build for x86-64 runs on every such processor and takes the form of 128 bits, about half as
fast for Argon2 as that of 256 bits.

- Move bytes with `Vectors.Shuffle`, not `Vector128.Shuffle`. The compiler turns the latter into a
  loop there, with which the form of 128 bits takes twice the time of the plain one.
- `IlcInstructionSet=avx2` brings the form of 256 bits. That program ends at its start on a
  processor without AVX2.

## Secrets in memory

`SecretWords` holds the blocks of Argon2, the working blocks of each thread, the first hash, the
state of BLAKE2b, and the state and unused bytes of a stream. Its arrays are pinned and are
cleared after a normal end, an exception and a cancel. `Derive` returns a `SecretBytes`, which
the caller disposes. The caller also clears the password.

No branch, table index or memory address depends on a secret, except the blocks that Argon2d reads,
and Argon2id after the first half of its first pass, as RFC 9106 specifies.

What the code cannot clear:

| Place | Keeps |
|---|---|
| Processor registers, and their copies when the system switches threads or the garbage collector stops one | The numbers of the last step, until other work overwrites them |
| The stack of the calling thread and of the helpers | Numbers the compiler moves there from registers |
| Swap and hibernation files, crash dumps | Whatever memory held at that moment |

A search of the process memory on Linux found parts of single Argon2 blocks in the first two places. It
found no password, first hash, tag, whole block or stream key.

## Using Argon2 in another program

Copy these files. They need .NET 10 and no package. They are under the Apache License 2.0:
pass on a copy of [`LICENSE`](../LICENSE), keep the notices, and mark the files you change.

| Module | Files |
|---|---|
| `qkeyhold-crypto/src` | `Argon2.cs`, `Argon2Block.cs`, `Argon2Fill.cs`, `Argon2Memory.cs`, `Blake2b.cs`, `LaneCrew.cs`, `SecretWords.cs`, `VectorForm.cs`, `Vectors.cs` |
| `qkeyhold-core/src` | `Cryptography/Argon2Cost.cs`, `Cryptography/IArgon2.cs`, `Security/SecretBytes.cs` |
