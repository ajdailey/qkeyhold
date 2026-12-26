using System.Runtime.CompilerServices;
using QKeyhold.Core.Cryptography;

namespace QKeyhold.Crypto;

/// <summary>Fills the memory of one derivation: RFC 9106, Sec 3.2, steps 5 and 6, and Sec 3.4.</summary>
/// <param name="cost">The cost.</param>
/// <param name="memory">The memory, whose first two blocks of each lane are set.</param>
/// <param name="laneLength">The blocks of a lane, a multiple of 4.</param>
/// <param name="form">How to compute.</param>
/// <param name="cancel">Asked every 64 blocks.</param>
internal sealed class Argon2Fill(
    Argon2Cost cost,
    Argon2Memory memory,
    int laneLength,
    VectorForm form,
    CancellationToken cancel
)
{
    /// <summary>The words a worker needs: four blocks.</summary>
    internal const int WorkWords = 4 * Argon2Block.Words;

    /// <summary>The parts of a pass. Lanes read each other's finished parts only.</summary>
    internal const int Slices = 4;

    private readonly int _lanes = (int)cost.Lanes;
    private readonly int _sliceLength = laneLength / Slices;

    /// <summary>Fills one slice of one lane. Several threads may, each on another lane.</summary>
    /// <param name="step">The pass times 4, plus the slice.</param>
    /// <param name="lane">The lane.</param>
    /// <param name="work">The worker's own <see cref="WorkWords"/> words.</param>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal void FillSlice(long step, int lane, Span<ulong> work)
    {
        var pass = step / Slices;
        var slice = (int)(step % Slices);
        var block = work[..Argon2Block.Words];
        var kept = work.Slice(Argon2Block.Words, Argon2Block.Words);
        var addresses = work.Slice(2 * Argon2Block.Words, Argon2Block.Words);
        var input = work.Slice(3 * Argon2Block.Words, Argon2Block.Words);
        // Whether the password stays out of the addresses.
        var isIndependent =
            cost.Variant == Argon2Variant.I
            || (cost.Variant == Argon2Variant.Id && pass == 0 && slice < Slices / 2);
        if (isIndependent)
        {
            input.Clear();
            input[0] = (ulong)pass;
            input[1] = (uint)lane;
            input[2] = (uint)slice;
            input[3] = (ulong)_lanes * (uint)laneLength;
            input[4] = cost.Passes;
            input[5] = (uint)cost.Variant;
        }
        var laneStart = lane * laneLength;
        var first = pass == 0 && slice == 0 ? 2 : 0;
        var isMixed = pass > 0 && cost.Version == Argon2Version.V13;
        for (var i = first; i < _sliceLength; i++)
        {
            if (i == first || i % 64 == 0)
            {
                cancel.ThrowIfCancellationRequested();
            }
            // Each compression leaves the block before the next one in its first argument.
            var isLost = i == first;
            if (isIndependent && (i == first || i % Argon2Block.Words == 0))
            {
                input[6]++;
                NextAddresses(block, kept, addresses, input);
                isLost = true;
            }
            var column = (slice * _sliceLength) + i;
            if (isLost)
            {
                memory[laneStart + (column == 0 ? laneLength : column) - 1].CopyTo(block);
            }
            var address = isIndependent ? addresses[i % Argon2Block.Words] : block[0];
            Argon2Block.Compress(
                form,
                block,
                kept,
                memory[Reference(pass, slice, lane, i, address)],
                memory[laneStart + column],
                isMixed
            );
        }
    }

    private void NextAddresses(
        Span<ulong> block,
        Span<ulong> kept,
        Span<ulong> addresses,
        ReadOnlySpan<ulong> input
    )
    {
        block.Clear();
        Argon2Block.Compress(form, block, kept, input, addresses, mixes: false);
        block.Clear();
        Argon2Block.Compress(form, block, kept, addresses, addresses, mixes: false);
    }

    /// <summary>Chooses the second block of a compression.</summary>
    /// <param name="pass">The pass.</param>
    /// <param name="slice">The slice.</param>
    /// <param name="lane">The lane.</param>
    /// <param name="i">The place in the slice.</param>
    /// <param name="address">J1 in the lower half, J2 in the upper.</param>
    /// <returns>The number of the block over all lanes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Reference(long pass, int slice, int lane, int i, ulong address)
    {
        var from = pass == 0 && slice == 0 ? lane : (int)((uint)(address >> 32) % (uint)_lanes);
        // The blocks that are finished: in the first pass those before this slice, later those of the
        // other three slices. Of the own lane, also those of this slice.
        var finished = pass == 0 ? slice * _sliceLength : laneLength - _sliceLength;
        var count = (ulong)(
            from == lane ? finished + i - 1
            : i == 0 ? finished - 1
            : finished
        );
        // Both products stay below 2^64: J1 has 32 bits and the count 24.
        var square = (ulong)(uint)address * (uint)address >> 32;
        var place = (int)(count - 1 - (count * square >> 32));
        var start = pass == 0 || slice == Slices - 1 ? 0 : (slice + 1) * _sliceLength;
        var column = start + place;
        return (from * laneLength) + (column >= laneLength ? column - laneLength : column);
    }
}
