using System.Buffers.Binary;
using System.Runtime.InteropServices;
using QKeyhold.Core.Cryptography;
using QKeyhold.Core.Security;

namespace QKeyhold.Crypto;

/// <summary>
/// Argon2d, Argon2i and Argon2id of RFC 9106, versions 0x10 and 0x13. Every buffer with key data is
/// pinned and is cleared when the call ends, also after an exception and a cancel.
/// </summary>
public sealed class Argon2 : IArgon2
{
    /// <summary>The most memory in KiB: 16 GiB.</summary>
    public const uint MostKibibytes = 1 << 24;

    /// <summary>The most lanes, as in RFC 9106.</summary>
    public const uint MostLanes = (1 << 24) - 1;

    /// <summary>The shortest tag, as in RFC 9106.</summary>
    public const int LeastTag = 4;

    /// <summary>The longest tag: 1 MiB. RFC 9106 allows 4 GiB.</summary>
    public const int MostTag = 1 << 20;

    /// <summary>The first hash and the two numbers that follow it, in words.</summary>
    private const int FirstWords = (Blake2b.MostBytes / 8) + 1;

    /// <summary>The input hashed between two questions for a cancel.</summary>
    private const int InputPart = 1 << 20;

    /// <summary>The blocks of a slice below which a helper costs more than it saves.</summary>
    private const int LeastShared = 64;

    private readonly VectorForm _form;

    /// <summary>Uses the fastest instructions of this processor.</summary>
    public Argon2()
        : this(VectorForms.Best) { }

    /// <summary>Uses the given form, for the tests.</summary>
    internal Argon2(VectorForm form) => _form = form;

    /// <summary>Starts a helper in the place of the thread pool, for the tests.</summary>
    internal Action<IThreadPoolWorkItem>? Start { get; init; }

    /// <summary>Runs before each slice of a lane on its thread, for the tests.</summary>
    internal Action<long, int>? SliceStarts { get; init; }

    /// <inheritdoc/>
    public bool Supports(Argon2Cost cost)
    {
        ArgumentNullException.ThrowIfNull(cost);
        return Enum.IsDefined(cost.Variant)
            && Enum.IsDefined(cost.Version)
            && cost.Passes >= 1
            && cost.Lanes is >= 1 and <= MostLanes
            && cost.Kibibytes <= MostKibibytes
            && cost.Kibibytes / 8 >= cost.Lanes;
    }

    /// <inheritdoc/>
    public SecretBytes Derive(
        ReadOnlySpan<byte> password,
        ReadOnlySpan<byte> salt,
        Argon2Cost cost,
        int tagLength,
        CancellationToken cancel
    ) => Derive(password, salt, [], [], cost, tagLength, cancel);

    /// <summary>Derives a tag with the two inputs more that RFC 9106 has.</summary>
    internal SecretBytes Derive(
        ReadOnlySpan<byte> password,
        ReadOnlySpan<byte> salt,
        ReadOnlySpan<byte> secret,
        ReadOnlySpan<byte> associated,
        Argon2Cost cost,
        int tagLength,
        CancellationToken cancel
    )
    {
        if (!Supports(cost))
        {
            throw new ArgumentException("Not a cost Argon2 has here.", nameof(cost));
        }
        ArgumentOutOfRangeException.ThrowIfLessThan(tagLength, LeastTag);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(tagLength, MostTag);
        cancel.ThrowIfCancellationRequested();

        // At most 2^24 blocks and 2^21 lanes, so every number below fits.
        var lanes = (int)cost.Lanes;
        var laneLength = (int)(cost.Kibibytes / (4 * cost.Lanes)) * Argon2Fill.Slices;
        var helpers = Math.Min(lanes, Environment.ProcessorCount) - 1;
        // The large part comes first: a lack of memory shows before the password is touched.
        using var memory = new Argon2Memory(lanes * laneLength);
        using var work = new SecretWords((helpers + 1) * Argon2Fill.WorkWords);
        using var hash = new Blake2b();
        using var first = new SecretWords(FirstWords);
        HashInputs(hash, first, password, salt, secret, associated, cost, tagLength, cancel);
        for (var lane = 0; lane < lanes; lane++)
        {
            cancel.ThrowIfCancellationRequested();
            for (var column = 0; column < 2; column++)
            {
                var numbers = first.Bytes[Blake2b.MostBytes..];
                BinaryPrimitives.WriteInt32LittleEndian(numbers, column);
                BinaryPrimitives.WriteInt32LittleEndian(numbers[4..], lane);
                LongHash(
                    hash,
                    first.Bytes,
                    MemoryMarshal.AsBytes(memory[(lane * laneLength) + column])
                );
            }
        }
        Fill(memory, work, cost, laneLength, helpers, cancel);

        var last = work.Words[..Argon2Block.Words];
        last.Clear();
        for (var lane = 0; lane < lanes; lane++)
        {
            var end = memory[((lane + 1) * laneLength) - 1];
            for (var i = 0; i < last.Length; i++)
            {
                last[i] ^= end[i];
            }
        }
        var tag = new SecretBytes(tagLength);
        try
        {
            LongHash(hash, work.Bytes[..(Argon2Block.Words * sizeof(ulong))], tag.Span);
            return tag;
        }
        catch
        {
            tag.Dispose();
            throw;
        }
    }

    private void Fill(
        Argon2Memory memory,
        SecretWords work,
        Argon2Cost cost,
        int laneLength,
        int helpers,
        CancellationToken cancel
    )
    {
        var fill = new Argon2Fill(cost, memory, laneLength, _form, cancel);
        var crew = new LaneCrew(
            (int)cost.Lanes,
            helpers,
            (step, lane, worker) =>
            {
                SliceStarts?.Invoke(step, lane);
                fill.FillSlice(
                    step,
                    lane,
                    work.Words.Slice(worker * Argon2Fill.WorkWords, Argon2Fill.WorkWords)
                );
            },
            Start
        );
        try
        {
            var alone = laneLength / Argon2Fill.Slices < LeastShared;
            for (var step = 0L; step < (long)cost.Passes * Argon2Fill.Slices; step++)
            {
                crew.Run(step, alone);
            }
        }
        finally
        {
            // Before the caller clears the memory.
            crew.Close();
        }
    }

    /// <summary>H0 of RFC 9106, Sec 3.2, step 1.</summary>
    private static void HashInputs(
        Blake2b hash,
        SecretWords first,
        ReadOnlySpan<byte> password,
        ReadOnlySpan<byte> salt,
        ReadOnlySpan<byte> secret,
        ReadOnlySpan<byte> associated,
        Argon2Cost cost,
        int tagLength,
        CancellationToken cancel
    )
    {
        hash.Begin(Blake2b.MostBytes);
        hash.Add(cost.Lanes);
        hash.Add((uint)tagLength);
        hash.Add(cost.Kibibytes);
        hash.Add(cost.Passes);
        hash.Add((uint)cost.Version);
        hash.Add((uint)cost.Variant);
        AddInput(hash, password, cancel);
        AddInput(hash, salt, cancel);
        AddInput(hash, secret, cancel);
        AddInput(hash, associated, cancel);
        hash.End(first.Bytes[..Blake2b.MostBytes]);
    }

    private static void AddInput(Blake2b hash, ReadOnlySpan<byte> input, CancellationToken cancel)
    {
        hash.Add((uint)input.Length);
        while (!input.IsEmpty)
        {
            cancel.ThrowIfCancellationRequested();
            var count = Math.Min(input.Length, InputPart);
            hash.Add(input[..count]);
            input = input[count..];
        }
    }

    /// <summary>The hash of any length, H' of RFC 9106, Sec 3.3.</summary>
    private static void LongHash(Blake2b hash, ReadOnlySpan<byte> input, Span<byte> output)
    {
        const int Half = Blake2b.MostBytes / 2;
        hash.Begin(Math.Min(output.Length, Blake2b.MostBytes));
        hash.Add((uint)output.Length);
        hash.Add(input);
        while (output.Length > Blake2b.MostBytes)
        {
            // Each hash gives its first half and is the input of the next. The output has room for the
            // whole one, so it needs no other buffer.
            var whole = output[..Blake2b.MostBytes];
            hash.End(whole);
            output = output[Half..];
            hash.Begin(Math.Min(output.Length, Blake2b.MostBytes));
            hash.Add(whole);
        }
        hash.End(output);
    }
}
