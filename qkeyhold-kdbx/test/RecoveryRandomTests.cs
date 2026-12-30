using QKeyhold.Core.Databases;
using QKeyhold.Core.Storage;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// Edits, recovery files and saves on three threads, with a lock in the middle that does not wait for them.
/// </summary>
public sealed class RecoveryRandomTests : RecoveryTest
{
    /// <summary>The number of cases to run instead of a few.</summary>
    private const string CountVariable = "QKEYHOLD_TEST_ROUNDS";

    /// <summary>The first seed; a failure names that of its round.</summary>
    private const string SeedVariable = "QKEYHOLD_TEST_SEED";

    /// <summary>The rounds of one case, which stay far below the limit for a test that hangs.</summary>
    private const int Rounds = 25;

    /// <summary>The first seed of each case.</summary>
    public static TheoryData<int> Seeds =>
        [
            .. Enumerable
                .Range(0, Number(CountVariable, 4))
                .Select(each => Number(SeedVariable, 1) + (each * Rounds)),
        ];

    /// <summary>
    /// Takes minutes. What an edit reported as done has to be in the database or in the recovery file,
    /// according to what the lock says.
    /// </summary>
    [Theory(Explicit = true)]
    [MemberData(nameof(Seeds))]
    public async Task No_edit_is_lost(int first)
    {
        // Waits for an edit or a turn go on by themselves.
        using var ends = new CancellationTokenSource();
        var rings = RingAsync(ends.Token);
        Dictionary<string, int> results = [];
        for (var seed = first; seed < first + Rounds; seed++)
        {
            var result = await RoundAsync(seed);
            results[result] = results.GetValueOrDefault(result) + 1;
        }
        await ends.CancelAsync();
        await rings;
        TestContext.Current.TestOutputHelper?.WriteLine(
            string.Join(", ", results.Select(each => $"{each.Key}: {each.Value}"))
        );
    }

    private async Task<string> RoundAsync(int seed)
    {
        var path = Folder.File($"{seed}.kdbx");
        await CreateAsync(path);
        var place = Store.Refer(path, Folder.Path);
        var session = await OpenAsync(at: place);
        List<string> done = [];
        var saves = 0;
        var stopAt = new SeededRandom(seed).Next(1, 25);
        var isOver = false;

        var edits = Task.Run(
            async () =>
            {
                var random = new SeededRandom(seed + 1_000_000);
                for (var i = 0; !Volatile.Read(ref isOver); i++)
                {
                    try
                    {
                        AddEntry(session, $"{i}");
                        lock (done)
                        {
                            done.Add($"{i}");
                        }
                    }
                    catch (InvalidOperationException)
                    {
                        // A save holds the database, or the lock has begun.
                    }
                    await PauseAsync(random);
                }
            },
            Cancel
        );
        var writes = Task.Run(
            async () =>
            {
                var random = new SeededRandom(seed + 2_000_000);
                while (!Volatile.Read(ref isOver))
                {
                    session.WriteRecovery(Cancel);
                    await PauseAsync(random);
                }
            },
            Cancel
        );
        var saving = Task.Run(
            async () =>
            {
                var random = new SeededRandom(seed + 3_000_000);
                while (!Volatile.Read(ref isOver))
                {
                    using var stop = new CancellationTokenSource();
                    try
                    {
                        var save = session.SaveAsync(false, stop.Token);
                        if (random.Next(3) == 0)
                        {
                            await stop.CancelAsync();
                        }
                        await save;
                    }
                    catch (Exception e)
                        when (e is OperationCanceledException or InvalidOperationException)
                    {
                        // Canceled, during an edit, or the session has ended.
                    }
                    Interlocked.Increment(ref saves);
                    await PauseAsync(random);
                }
            },
            Cancel
        );
        await Wait.Until(() => Volatile.Read(ref saves) >= stopAt / 5 && Count() >= stopAt);

        // The others go on during it.
        var result = await Task.Run(session.LockAsync, Cancel).Bounded();
        Volatile.Write(ref isOver, true);
        await Task.WhenAll(edits, writes, saving).Bounded();

        using var next = await OpenAsync(at: place);
        using var found = await UnsavedVersions.FindAsync(next, Cancel).Bounded();
        Assert.True(found.Skipped.Count == 0, $"Seed {seed}: {found.Skipped.Count} left out.");
        Assert.True(found.Versions.Count <= 1, $"Seed {seed}: {found.Versions.Count} versions.");
        string[] kept;
        if (found.Versions.Count == 1)
        {
            Assert.True(result is LockResult.Kept, $"Seed {seed}: {result}, and a version.");
            Assert.True(found.Versions[0].IsBasedOnPresent, $"Seed {seed}: an old stamp.");
            using var recovered = Opened(
                await UnsavedVersions.OpenAsync(next, found.Versions[0], Cancel)
            );
            kept = Titles(recovered);
            Assert.IsType<SaveResult.Saved>(await recovered.SaveAsync(false, Cancel));
        }
        else
        {
            Assert.True(result is LockResult.Complete, $"Seed {seed}: {result}, and no version.");
            kept = Titles(next);
        }
        Assert.True(
            done.SequenceEqual(kept),
            $"Seed {seed}: {result}, {done.Count} edits, {kept.Length} kept."
        );
        Assert.True(Everything().Length == 0, $"Seed {seed}: a file is left.");
        return result.GetType().Name;

        int Count()
        {
            lock (done)
            {
                return done.Count;
            }
        }
    }

    private static async Task PauseAsync(SeededRandom random)
    {
        for (var i = random.Next(20); i > 0; i--)
        {
            await Task.Yield();
        }
    }

    /// <summary>Rings short waits, and never the limit of a lock.</summary>
    private async Task RingAsync(CancellationToken cancel)
    {
        while (!cancel.IsCancellationRequested)
        {
            await Task.Yield();
            Clock.RingUpTo(TimeSpan.FromMilliseconds(100));
        }
    }

    private static int Number(string name, int usual) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out var number) ? number : usual;
}
