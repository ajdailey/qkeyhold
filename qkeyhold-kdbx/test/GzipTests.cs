using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>The end of the compressed data is written here, so another reader has to take it.</summary>
public sealed class GzipTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(300_000, false)]
    [InlineData(300_000, true)]
    public void Content_is_one_member_that_others_expand(int length, bool isRandom)
    {
        var content = new byte[length];
        if (isRandom)
        {
            RandomNumberGenerator.Fill(content);
        }
        using var target = new Collected();
        using (var writer = new GzipWriter(target))
        {
            writer.Write(content);
            writer.Complete();
        }

        var file = target.Bytes.ToArray();
        Assert.True(target.IsCompleted);
        // No noise behind the last block, which is stored and empty.
        Assert.Equal([1, 0, 0, 0xFF, 0xFF], file[^13..^8]);
        Assert.Equal((uint)length, BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(^4..)));
        using var expanded = new MemoryStream();
        using (var gzip = new GZipStream(new MemoryStream(file), CompressionMode.Decompress))
        {
            gzip.CopyTo(expanded);
        }
        Assert.Equal(content, expanded.ToArray());
    }

    [Fact]
    public void A_failure_of_the_target_reaches_the_caller()
    {
        using var target = new Collected { Failure = new IOException("Mock") };
        using var writer = new GzipWriter(target);

        Assert.Same(target.Failure, Assert.Throws<IOException>(() => writer.Write(new byte[10])));
        Assert.Same(target.Failure, Assert.Throws<IOException>(writer.Complete));
        Assert.False(target.IsCompleted);
    }

    /// <summary>
    /// What <see cref="LibraryBuffer"/> expects of .NET. When this fails after an update, the array of the
    /// library stays behind with compressed content.
    /// </summary>
    [Theory]
    [InlineData(CompressionMode.Compress)]
    [InlineData(CompressionMode.Decompress)]
    public void The_array_of_the_library_is_cleared(CompressionMode mode)
    {
        var content = RandomNumberGenerator.GetBytes(20_000);
        using var target = new MemoryStream();
        if (mode == CompressionMode.Decompress)
        {
            using var writer = new DeflateStream(target, CompressionLevel.Optimal, leaveOpen: true);
            writer.Write(content);
        }
        target.Position = 0;
        new LibraryBuffer().Provide();
        var array = ArrayPool<byte>.Shared.Rent(8192);
        ArrayPool<byte>.Shared.Return(array);

        using (var stream = new DeflateStream(target, mode, leaveOpen: true))
        {
            if (mode == CompressionMode.Decompress)
            {
                stream.ReadExactly(content);
            }
            else
            {
                stream.Write(content);
            }
            Assert.Same(array, Buffer(stream));
            Assert.True(array.AsSpan().ContainsAnyExcept((byte)0));
        }
        LibraryBuffer.Clear();

        Assert.False(array.AsSpan().ContainsAnyExcept((byte)0));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Writing_and_reading_provide_the_array_and_clear_it(bool isRead)
    {
        var content = RandomNumberGenerator.GetBytes(20_000);
        using var target = new Collected();
        if (isRead)
        {
            Compress(content, target);
        }
        using var source = new MemoryStream([.. target.Bytes]);
        var other = ArrayPool<byte>.Shared.Rent(8192);
        ArrayPool<byte>.Shared.Return(other);

        if (isRead)
        {
            var budget = new Budget(new KdbxLimits(), CancellationToken.None);
            using var buffers = new GzipBuffers();
            using var stream = new GzipContentStream(source, budget, buffers);
            stream.ReadExactly(content);
        }
        else
        {
            Compress(content, target);
        }

        var array = ArrayPool<byte>.Shared.Rent(8192);
        ArrayPool<byte>.Shared.Return(array);
        Assert.NotSame(other, array);
        Assert.False(array.AsSpan().ContainsAnyExcept((byte)0));
    }

    private static void Compress(byte[] content, Collected target)
    {
        using var writer = new GzipWriter(target);
        writer.Write(content);
        writer.Complete();
    }

    /// <summary>The compressor is gone, so the noise fails. The array is cleared even so.</summary>
    [Fact]
    public void A_failure_of_the_noise_leaves_no_content_in_the_array()
    {
        using var target = new Collected();
        using var writer = new GzipWriter(target);
        writer.Write(RandomNumberGenerator.GetBytes(20_000));
        var array = Buffer(Compressor(writer))!;
        Compressor(writer).Dispose();
        Assert.True(array.AsSpan().ContainsAnyExcept((byte)0));

        Assert.Throws<ObjectDisposedException>(writer.Dispose);

        Assert.False(array.AsSpan().ContainsAnyExcept((byte)0));
    }

    /// <summary>What the expansion of .NET would join or drop.</summary>
    [Fact]
    public void Anything_but_one_member_is_refused()
    {
        var content = new byte[(10 << 16) + 5];
        new SeededRandom(1).Bytes(5000).CopyTo(content, 0);
        var member = MockFile.Compress(content);
        // GZipStream writes nothing for it.
        var empty = Convert.FromHexString("1F8B080000000000000303000000000000000000");
        // Ends with the checksum and the length of the content. The length of the extra field would swallow
        // the start of the member of zeros.
        byte[] crafted = [.. member, 0x1F, 0x8B, 8, 4, .. member[^8..]];
        // The same mark in the content, where the expansion takes no notice of it.
        byte[] marks = [.. Enumerable.Repeat((byte[])[0x1F, 0x8B], 5000).SelectMany(each => each)];
        var stored = Stored(marks);

        Assert.Equal(content, Expand(member));
        Assert.Empty(Expand(empty));
        Assert.Equal(marks, Expand(stored));
        Assert.Equal(marks, Expand(MockFile.Compress(marks)));
        foreach (
            var data in (byte[][])
                [
                    [.. member, .. member],
                    [.. MockFile.Compress([1]), .. MockFile.Compress([2])],
                    [.. member, .. empty],
                    [.. empty, .. member],
                    [.. Enumerable.Repeat(empty, 1000).SelectMany(each => each), .. member],
                    [.. stored, .. member],
                    crafted,
                    [.. member, 0],
                    [.. member, 0x1F],
                    [.. member, 0x1F, 0x8B],
                    [.. member, .. new byte[100]],
                    member[..^1],
                    member[..^8],
                    member[..(member.Length / 2)],
                    empty[..^1],
                ]
        )
        {
            Assert.True(
                Record.Exception(() => Expand(data))
                    is KdbxException { Error: DatabaseError.InvalidContent }
                        or InvalidDataException
            );
        }
    }

    /// <summary>
    /// The zeros behind the content do not go through a buffer of the caller that has room for a byte.
    /// </summary>
    [Theory]
    [InlineData(16)]
    [InlineData(4095)]
    [InlineData(8191)]
    [InlineData(100_000)]
    public void The_end_takes_few_calls_whatever_room_there_is(int length)
    {
        using var source = new MemoryStream(MockFile.Compress(new byte[length]));
        using var buffers = new GzipBuffers();
        using var stream = new GzipContentStream(source, Unlimited, buffers);
        stream.ReadExactly(new byte[length]);
        var calls = stream.Calls;

        Assert.Equal(0, stream.Read(new byte[1]));

        Assert.InRange(stream.Calls - calls, 1, 20);
    }

    /// <summary>With the same arrays, one after the other.</summary>
    [Fact]
    public void Many_streams_share_their_buffers()
    {
        using var buffers = new GzipBuffers();
        for (var i = 1; i < 100; i++)
        {
            var content = RandomNumberGenerator.GetBytes(i * 100);
            using var source = new MemoryStream(MockFile.Compress(content));
            using var target = new MemoryStream();
            using (var stream = new GzipContentStream(source, Unlimited, buffers))
            {
                stream.CopyTo(target);
            }
            Assert.Equal(content, target.ToArray());
            Assert.False(buffers.Compressed.AsSpan().ContainsAnyExcept((byte)0));
            Assert.False(buffers.Rest.AsSpan().ContainsAnyExcept((byte)0));
        }
    }

    /// <summary>The rest of the content, which a stream reads when the caller stops early.</summary>
    [Fact]
    public void The_rest_does_not_stay_in_the_buffers()
    {
        using var source = new MemoryStream(
            MockFile.Compress(RandomNumberGenerator.GetBytes(100_000))
        );
        using var buffers = new GzipBuffers();
        using (var stream = new GzipContentStream(source, Unlimited, buffers))
        {
            stream.ReadExactly(new byte[10]);
        }

        Assert.Equal(source.Length, source.Position);
        Assert.False(buffers.Rest.AsSpan().ContainsAnyExcept((byte)0));
    }

    /// <summary>The expansion takes no zeros then, so none are written over it.</summary>
    [Fact]
    public void The_rest_of_broken_data_does_not_stay_either()
    {
        var content = RandomNumberGenerator.GetBytes(20_000);
        byte[] data =
        [
            .. (byte[])[0x1F, 0x8B, 8, 0, 0, 0, 0, 0, 0, 0xFF, 0],
            .. BitConverter.GetBytes((ushort)content.Length),
            .. BitConverter.GetBytes((ushort)~content.Length),
            .. content,
            // A block of a kind there is not.
            7,
        ];
        using var source = new MemoryStream(data);
        using var buffers = new GzipBuffers();
        using (var stream = new GzipContentStream(source, Unlimited, buffers))
        {
            stream.ReadExactly(new byte[10]);
        }

        Assert.False(buffers.Rest.AsSpan().ContainsAnyExcept((byte)0));
    }

    [Fact]
    public void The_key_of_AES_is_disposed_with_the_stream()
    {
        using var source = new MemoryStream(new byte[16]);
        using var transform = new Transform();

        new AesStream(source, transform).Dispose();

        Assert.True(transform.IsDisposed);
    }

    private static Budget Unlimited => new(new KdbxLimits(), CancellationToken.None);

    private static byte[] Expand(byte[] data)
    {
        using var source = new MemoryStream(data);
        using var buffers = new GzipBuffers();
        using var stream = new GzipContentStream(source, Unlimited, buffers);
        using var target = new MemoryStream();
        stream.CopyTo(target);
        return target.ToArray();
    }

    /// <summary>One member that is not compressed.</summary>
    private static byte[] Stored(byte[] content)
    {
        using var target = new MemoryStream();
        using (var gzip = new GZipStream(target, CompressionLevel.NoCompression))
        {
            gzip.Write(content);
        }
        return target.ToArray();
    }

    private sealed class Transform : ICryptoTransform
    {
        internal bool IsDisposed { get; private set; }

        public bool CanReuseTransform => false;

        public bool CanTransformMultipleBlocks => true;

        public int InputBlockSize => 16;

        public int OutputBlockSize => 16;

        public void Dispose() => IsDisposed = true;

        public int TransformBlock(
            byte[] inputBuffer,
            int inputOffset,
            int inputCount,
            byte[] outputBuffer,
            int outputOffset
        ) => inputCount;

        public byte[] TransformFinalBlock(byte[] inputBuffer, int inputOffset, int inputCount) =>
            [];
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_deflate")]
    private static extern ref DeflateStream Compressor(GzipWriter writer);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_buffer")]
    private static extern ref byte[]? Buffer(DeflateStream stream);

    private sealed class Collected : WriteOnlyStream
    {
        internal List<byte> Bytes { get; } = [];

        internal bool IsCompleted { get; private set; }

        internal IOException? Failure { get; init; }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (Failure is not null)
            {
                throw Failure;
            }
            Bytes.AddRange(buffer);
        }

        internal override void Complete() => IsCompleted = true;
    }
}
