using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>The cost of a key derivation: its limits, and how a cancel ends it.</summary>
public sealed class KeyCostTests
{
    /// <summary>
    /// The result names what the file asks for. No memory is taken: the largest value here is one
    /// a computer does not have.
    /// </summary>
    [Fact]
    public void A_cost_over_the_limit_is_returned_and_not_paid()
    {
        (byte[] Parameters, KeyDerivationCost Cost)[] cases =
        [
            (
                MockFile.AesKdf(ulong.MaxValue),
                new KeyDerivationCost(KeyDerivationFunction.AesKdf, ulong.MaxValue, 0, 1)
            ),
            (
                MockFile.Argon2(1, int.MaxValue, 1),
                new KeyDerivationCost(KeyDerivationFunction.Argon2d, 1, int.MaxValue, 1)
            ),
            (
                MockFile.Argon2(1, 1UL << 31, 1),
                new KeyDerivationCost(KeyDerivationFunction.Argon2d, 1, 1UL << 31, 1)
            ),
            (
                MockFile.Argon2(1, 1UL << 34, 1),
                new KeyDerivationCost(KeyDerivationFunction.Argon2d, 1, 1UL << 34, 1)
            ),
            (
                MockFile.Argon2(int.MaxValue, 1 << 20, 1),
                new KeyDerivationCost(KeyDerivationFunction.Argon2d, int.MaxValue, 1 << 20, 1)
            ),
            (
                MockFile.Argon2(1, 1 << 20, 65),
                new KeyDerivationCost(KeyDerivationFunction.Argon2d, 1, 1 << 20, 65)
            ),
        ];
        Assert.All(cases, each =>
        {
            using var credentials = Fixture.Credentials(Fixture.Password);
            var before = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(
                new OpenResult.OverLimit(each.Cost, KeyDerivationLimits.Default),
                Fixture.Open(MockFile.Version4().With(11, each.Parameters).Build(), credentials)
            );
            Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1 << 20);
        });
        using var password = Fixture.Credentials(Fixture.Password);
        Assert.IsType<OpenResult.OverLimit>(
            Fixture.Open(
                MockFile.Version3().With(6, BitConverter.GetBytes(ulong.MaxValue)).Build(),
                password
            )
        );
    }

    [Fact]
    public void The_caller_can_raise_the_limit()
    {
        using var credentials = Fixture.Credentials(Fixture.Password);
        var file = Fixture.Read("keepass-40-aes-aeskdf-password.kdbx");
        var low = KeyDerivationLimits.Default with { Rounds = 5002 };

        Assert.IsType<OpenResult.OverLimit>(Open(file, credentials, low));
        var opened = Assert.IsType<OpenResult.Opened>(
            Open(file, credentials, low with { Rounds = 5003 })
        );
        opened.Database.Dispose();
    }

    /// <summary>Values the format or RFC 9106 does not allow, whatever the limit is.</summary>
    [Theory]
    [InlineData(0, 1 << 20, 1, 0x13, 32, DatabaseError.InvalidContent)]
    [InlineData(1, 0, 1, 0x13, 32, DatabaseError.InvalidContent)]
    [InlineData(1, 8191, 1, 0x13, 32, DatabaseError.InvalidContent)]
    [InlineData(1, 1 << 20, 0, 0x13, 32, DatabaseError.InvalidContent)]
    [InlineData(1, 1 << 20, 129, 0x13, 32, DatabaseError.InvalidContent)]
    [InlineData(1, 1 << 20, 1, 0x13, 7, DatabaseError.InvalidContent)]
    [InlineData(1, 1 << 20, 1, 0x12, 32, DatabaseError.UnsupportedKeyDerivation)]
    [InlineData(1, 1L << 42, 1, 0x13, 32, DatabaseError.InvalidContent)]
    [InlineData(1, -1, 1, 0x13, 32, DatabaseError.InvalidContent)]
    [InlineData(-1, 1 << 20, 1, 0x13, 32, DatabaseError.InvalidContent)]
    public void Values_outside_the_format_are_refused(
        long passes,
        long memory,
        uint lanes,
        uint version,
        int saltLength,
        DatabaseError error
    ) =>
        Assert.Equal(
            error,
            Fixture.Refusal(
                MockFile
                    .Version4()
                    .With(
                        11,
                        MockFile.Argon2((ulong)passes, (ulong)memory, lanes, version, saltLength)
                    )
                    .Build()
            )
        );

    /// <summary>
    /// One step above what Argon2 takes here, with every limit lifted and with the default ones: nobody
    /// is asked to accept a cost that cannot be paid.
    /// </summary>
    [Theory]
    [InlineData(1, (1L << 34) + 1024, 1)]
    [InlineData(1, (1L << 42) - 1024, 1)]
    [InlineData(1, 1L << 37, 0x00FFFFFF)]
    public void A_cost_nothing_here_can_pay_is_refused(long passes, long memory, int lanes)
    {
        var file = MockFile
            .Version4()
            .With(11, MockFile.Argon2((ulong)passes, (ulong)memory, (uint)lanes))
            .Build();
        using var credentials = Fixture.Credentials(Fixture.Password);
        foreach (
            var limits in (KeyDerivationLimits[])
                [
                    KeyDerivationLimits.Default,
                    new(ulong.MaxValue, ulong.MaxValue, ulong.MaxValue, uint.MaxValue),
                ]
        )
        {
            Assert.Equal(
                new OpenResult.Refused(DatabaseError.UnsupportedKeyDerivation),
                Open(file, credentials, limits)
            );
        }
    }

    /// <summary>
    /// The work asked for takes hours, so the test ends in time only if the cancel takes effect. The
    /// cancel comes from another thread while the derivation runs.
    /// </summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    public async Task A_cancel_ends_the_derivation(bool isArgon2, uint lanes)
    {
        var file = MockFile
            .Version4()
            .With(
                11,
                isArgon2 ? MockFile.Argon2(1_000_000, 16 << 20, lanes) : MockFile.AesKdf(1UL << 50)
            )
            .Build();
        using var credentials = Fixture.Credentials(Fixture.Password);
        using var cancel = new CancellationTokenSource();
        using var stream = new SignalStream(file);
        var limits = new KeyDerivationLimits(ulong.MaxValue, ulong.MaxValue, ulong.MaxValue, 64);
        var open = Task.Run(
            () => Engine.Reader().Open(stream, credentials, limits, cancel.Token),
            TestContext.Current.CancellationToken
        );
        await stream.HeaderRead.Bounded();
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => open.Bounded());
    }

    [Fact]
    public void A_cancel_before_the_start_ends_the_opening()
    {
        using var credentials = Fixture.Credentials(Fixture.Password);
        foreach (var file in (MockFile[])[MockFile.Version3(), MockFile.Version4()])
        {
            Assert.ThrowsAny<OperationCanceledException>(() =>
                Engine
                    .Reader()
                    .Open(
                        new MemoryStream(file.Build()),
                        credentials,
                        KeyDerivationLimits.Default,
                        new CancellationToken(true)
                    )
            );
        }
    }

    private static OpenResult Open(
        byte[] file,
        DatabaseCredentials credentials,
        KeyDerivationLimits limits
    ) =>
        Engine
            .Reader()
            .Open(
                new MemoryStream(file),
                credentials,
                limits,
                TestContext.Current.CancellationToken
            );

    /// <summary>
    /// Tells when the header is read. The derivation is what comes next, and it reads nothing.
    /// </summary>
    private sealed class SignalStream(byte[] file) : MemoryStream(file)
    {
        private readonly TaskCompletionSource _read = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        private readonly long _end = HeaderEnd(file);

        internal Task HeaderRead => _read.Task;

        public override int Read(Span<byte> buffer)
        {
            var count = base.Read(buffer);
            if (Position >= _end)
            {
                _read.TrySetResult();
            }
            return count;
        }

        private static long HeaderEnd(byte[] file)
        {
            using var stream = new MemoryStream(file);
            Assert.IsType<InspectResult.Header>(Engine.Reader().Inspect(stream, default));
            return stream.Position;
        }
    }
}
