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
| Password, salt | Any length a span has. RFC 9106 recommends a salt of 16 bytes; the caller checks it |
| ChaCha20 | 256 GiB for one key and nonce. `Process` refuses more and changes nothing |

- `Argon2.Supports` tells whether a cost is in range. `Derive` throws `ArgumentException` for
  another one.
- `Derive` throws `OutOfMemoryException` when .NET cannot get the memory. Linux can promise memory it
  does not have: it then ends the program, and nothing here can prevent that. A caller with a cost
  from a file therefore sets lower limits of its own first.
- An empty or short salt is accepted. The caller refuses it.
- The limits of the KDBX format are not here but in `qkeyhold-kdbx`.
- The code expects a processor that stores the lowest byte first, as all targets do.

## Threads

- `Argon2.Derive` blocks: call it through `Workers`. The calling thread fills lanes too, with as
  many threads of the pool as there are lanes, up to the number of processors.
- `LaneCrew` waits only for a helper that is at work. A full thread pool costs speed and does not
  stop the derivation.
- When `Derive` returns or throws, no helper works on its memory or will.
- A cancel is seen within 64 blocks on every thread, with one lane too. It is not seen while the
  memory is taken or cleared. After the last blocks it comes too late: `Derive` returns the tag, which
  the caller disposes.
- A stream can be disposed on another thread while it runs. `Dispose` waits for the end of a part of
  64 KiB. The running `Process` then sets all bytes of its call to zero and throws
  `ObjectDisposedException`. Without that, the rest would be a stream without a key, which everybody
  can compute.
- The password of `Derive` is a span, so a clearing during the call shows nowhere: the tag would be
  that of zeros. The caller keeps it until the call has ended. A caller whose `SecretBytes` another
  thread can dispose passes a `Copy`.

## Speed

Each algorithm has a form with plain numbers and one with vectors of 128 bits; Argon2 and
ChaCha20 also one of 256 bits. The processor decides which runs. All give the same result, and
the tests run all of them on every processor.

CPU time with the .NET runtime on an 8700B (AVX2) under load, the shortest of 3 to 9 runs:

| Work | BouncyCastle 2.7.0 | Here |
|---|---|---|
| Argon2id, 64 MiB, 2 passes, 1 lane | 361 ms | 110 ms |
| Argon2d, 64 MiB, 2 passes, 4 lanes | 364 ms | 142 ms |
| Argon2id, 1 GiB, 1 pass, 1 lane | 4,813 ms | 1,659 ms |
| Argon2id, 1 GiB, 1 pass, 4 lanes | 4,441 ms | 1,881 ms |
| ChaCha20, 256 MiB | 1,183 ms | 106 ms |
| Salsa20, 256 MiB | 1,290 ms | 382 ms |

### Native build

A native build for x86-64 runs on every such processor and takes the form of 128 bits, also where the
processor has AVX2. Time on an i7-7700 (AVX2) under load, one lane, the median of 5 runs:

| Work | Runtime, 256 bits | Native, 128 bits | Native, plain |
|---|---|---|---|
| Argon2id, 64 MiB, 2 passes | 91 ms | 186 ms | 248 ms |
| Argon2id, 256 MiB, 8 passes | 1,373 ms | 3,032 ms | 3,574 ms |
| Argon2id, 1 GiB, 2 passes | 1,906 ms | 4,410 ms | 5,200 ms |
| ChaCha20, 256 MiB | 128 ms | 898 ms | 2,301 ms |

- Move bytes with `Vectors.Shuffle`, not `Vector128.Shuffle`. The compiler turns the latter into a
  loop there, with which the form of 128 bits takes twice the time of the plain one.
- `IlcInstructionSet=avx2` brings the form of 256 bits: 109 ms for the first row. That program
  ends at its start on a processor without AVX2.

## Secrets in memory

`SecretWords` holds the blocks of Argon2, the working blocks of each thread, the first hash, the
state of BLAKE2b, and the state and unused bytes of a stream. Its arrays are pinned and are
cleared after a normal end, an exception and a cancel. `Derive` returns a `SecretBytes`, which
the caller disposes. The caller also clears the password.

No branch, table index or memory address depends on a secret, except the blocks that Argon2d reads,
and Argon2id after the first half of its first pass. The algorithm wants that.

What the code cannot clear:

| Place | Keeps |
|---|---|
| Processor registers, and their copies when the system switches threads or the garbage collector stops one | The numbers of the last step, until other work overwrites them |
| The stack of the calling thread and of the helpers | Numbers the compiler moves there from registers |
| Swap and hibernation files, crash dumps | Whatever memory held at that moment |

A search of the process memory on Linux, with collections forced during the work, found parts of 16
bytes or less of single Argon2 blocks on stacks and in native memory. It found no password, first
hash, tag, whole block or stream key, after a normal end, an exception and a cancel.

## Using Argon2 in another program

Copy these files. They need .NET 10 and no package. They are under the Apache License 2.0:
pass on a copy of [`LICENSE`](../LICENSE), keep the notices, and mark the files you change.

| Module | Files |
|---|---|
| `qkeyhold-crypto/src` | `Argon2.cs`, `Argon2Block.cs`, `Argon2Fill.cs`, `Argon2Memory.cs`, `Blake2b.cs`, `LaneCrew.cs`, `SecretWords.cs`, `VectorForm.cs`, `Vectors.cs` |
| `qkeyhold-core/src` | `Cryptography/Argon2Cost.cs`, `Cryptography/IArgon2.cs`, `Security/SecretBytes.cs` |
