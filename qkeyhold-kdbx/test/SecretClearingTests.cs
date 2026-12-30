using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>The values of a database, their pool and the buffer they are read into are cleared.</summary>
public sealed class SecretClearingTests
{
    [Fact]
    public void Dispose_clears_the_values_and_no_text_shows_them()
    {
        var database = MockDocument.Open(
            MockFile.Version4(
                MockFile.Wrap(
                    MockFile.Entry("<String><Key>k</Key><Value>mock value</Value></String>")
                )
            )
        );
        var value = database.Root.Group.Entries[0].Fields[0].Value!;
        Assert.Equal("(secret)", value.ToString());
        Assert.DoesNotContain(
            "mock value",
            $"{database.Root.Group.Entries[0].Fields[0]}",
            StringComparison.Ordinal
        );

        database.Dispose();

        Assert.Throws<ObjectDisposedException>(value.ToText);
        Assert.Equal(KeyDerivationFunction.AesKdf, database.Header.KeyDerivation.Function);
    }

    [Fact]
    public void Large_and_small_values_share_a_pool()
    {
        using var pool = new SecretPool(new Budget(new KdbxLimits(), default));
        using var buffer = new SecretBuffer();
        var values = new List<SecretValue>();
        int[] lengths = [0, 1, 16384, 16385, 60_000, 3, 70_000, 16384, 16384, 16384];
        foreach (var length in lengths)
        {
            buffer.GetSpan(length)[..length].Fill((byte)(values.Count + 1));
            buffer.Advance(length);
            values.Add(pool.Take(buffer, false));
            Assert.Equal(0, buffer.Length);
        }

        for (var i = 0; i < lengths.Length; i++)
        {
            Assert.Equal(lengths[i], values[i].Length);
            Assert.DoesNotContain(values[i].Bytes(), each => each != i + 1);
        }
        pool.Dispose();
        Assert.True(pool.IsCleared);
    }

    /// <summary>Bytes in the room count too: a read that fails halfway has written some.</summary>
    [Fact]
    public void A_buffer_clears_what_it_leaves()
    {
        using var buffer = new SecretBuffer();
        var first = buffer.GetSpan(10);
        first.Fill(1);
        buffer.Advance(10);
        buffer.GetSpan(1 << 19)[0] = 2;
        Assert.True(first.IndexOfAnyExcept((byte)0) < 0);

        Assert.Equal(1, buffer.Span[9]);
        var second = buffer.Span;
        buffer.Clear();
        Assert.True(second.IndexOfAnyExcept((byte)0) < 0);

        var room = buffer.GetSpan();
        room.Fill(3);
        buffer.Dispose();
        Assert.True(room.IndexOfAnyExcept((byte)0) < 0);
    }
}
