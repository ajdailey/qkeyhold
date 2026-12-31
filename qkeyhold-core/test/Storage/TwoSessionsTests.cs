using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Storage;

/// <summary>The same database open twice, in one process and in two.</summary>
public sealed class TwoSessionsTests : StoreTest
{
    private const string PathVariable = "QKEYHOLD_TEST_SAVE_PATH";

    [Fact]
    public async Task The_second_save_from_the_same_version_is_refused()
    {
        var (first, second) = (Store(), Store());
        var stamp = await StampAsync(second);

        Is<SaveResult.Saved>(await SaveAsync(first));
        var result = await SaveFromAsync(second, stamp);

        Assert.Equal(new SaveResult.Changed(false), result);
        Assert.Equal(New, File.ReadAllText(FilePath));
        Assert.Equal([Old], Backups(first));
    }

    [Fact]
    public async Task Of_two_saves_at_once_one_is_made()
    {
        for (var i = 0; i < 20; i++)
        {
            File.WriteAllText(FilePath, Old);
            var (first, second) = (Store(), Store());
            var (one, other) = (await StampAsync(first), await StampAsync(second));

            var results = await Task.WhenAll(
                    Task.Run(() => SaveFromAsync(first, one), Cancel),
                    Task.Run(() => SaveFromAsync(second, other), Cancel)
                )
                .Bounded();

            Assert.Single(results.OfType<SaveResult.Saved>());
        }
        Assert.Equal(["mock.kdbx"], Left());
    }

    /// <summary>The first is at its move, where it does not look at the file any more.</summary>
    [Fact]
    public async Task A_save_waits_for_the_move_of_another_session()
    {
        Clock.Step = OsTraits.Patience / 4;
        var first = Store();
        var stamp = await StampAsync(first);
        SaveResult? second = null;
        first.Step = step =>
        {
            if (step == SaveStep.ComparedAgain)
            {
                second = Task.Run(() => SaveFromAsync(Store(), stamp), Cancel)
                    .GetAwaiter()
                    .GetResult();
            }
        };

        Is<SaveResult.Saved>(await SaveFromAsync(first, stamp, New));

        Assert.Equal(new SaveResult.Failed(SaveError.Held), second);
        Assert.Equal(New, File.ReadAllText(FilePath));
    }

    /// <summary>
    /// The first save fails after its backup and takes it back. Another one must not count on that backup
    /// in the meantime.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task No_save_counts_on_a_backup_that_goes(bool isOtherProcess)
    {
        var second = "";
        var os = new Between
        {
            BeforeBackupGoes = () =>
                second = Task.Run(SecondAsync, Cancel).GetAwaiter().GetResult(),
        };
        var first = Store(os);
        first.Step = step =>
        {
            if (step == SaveStep.Protected)
            {
                throw new IOException("mock", 5);
            }
        };

        Assert.Equal(new SaveResult.Failed(SaveError.Failed), await SaveAsync(first));

        Assert.Contains(nameof(SaveError.Held), second, StringComparison.Ordinal);
        Assert.Equal(Old, File.ReadAllText(FilePath));
        Assert.Empty(Backups(first));
        await HeldFiles.ReleasedAsync(Folder.Path);

        async Task<string> SecondAsync()
        {
            if (!isOtherProcess)
            {
                Clock.Step = OsTraits.Patience / 4;
                return $"{await SaveAsync(Store(), Theirs)}";
            }
            var (code, text) = await ChildTest.RunAsync(
                typeof(TwoSessionsTests),
                nameof(Saves),
                [(PathVariable, Folder.Path), .. ChildTest.Temporary(Folder.Path)]
            );
            return code == 0 ? File.ReadAllText(Folder.File("result")) : text;
        }
    }

    /// <summary>
    /// The first save was made and deletes the older backups. Another one has made its backup meanwhile,
    /// fails and takes it back.
    /// </summary>
    [Fact]
    public async Task No_backup_goes_for_one_that_goes_as_well()
    {
        using var isBackedUp = new ManualResetEventSlim();
        using var isFirstDone = new ManualResetEventSlim();
        Task<SaveResult>? other = null;
        var os = new Between
        {
            BeforePrune = () =>
            {
                Clock.Step = OsTraits.Patience / 4;
                var second = Store(backups: 1);
                second.Step = step =>
                {
                    if (step == SaveStep.BackedUp)
                    {
                        isBackedUp.Set();
                        isFirstDone.Wait(TestSettings.Bound, Cancel);
                        throw new IOException("mock", 5);
                    }
                };
                other = Task.Run(() => SaveAsync(second, Theirs), Cancel);
                WaitHandle.WaitAny(
                    [isBackedUp.WaitHandle, ((IAsyncResult)other).AsyncWaitHandle],
                    TestSettings.Bound
                );
            },
        };
        var first = Store(os, backups: 1);

        Is<SaveResult.Saved>(await SaveAsync(first));
        isFirstDone.Set();

        Is<SaveResult.Failed>(await other!.Bounded());
        Assert.Equal([Old], Backups(first));
    }

    /// <summary>Runs only when named, by the test below.</summary>
    [Fact(Explicit = true)]
    public async Task Saves()
    {
        var folder = Environment.GetEnvironmentVariable(PathVariable)!;
        var store = Store(folder);
        var result = await SaveAsync(store, Theirs, Path.Combine(folder, "home", "mock.kdbx"));
        await File.WriteAllTextAsync(Path.Combine(folder, "result"), $"{result}", Cancel);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_session_of_another_process_is_seen(bool isAtTheMove)
    {
        var store = Store();
        var stamp = await StampAsync(store);
        async Task OtherAsync()
        {
            var (code, text) = await ChildTest.RunAsync(
                typeof(TwoSessionsTests),
                nameof(Saves),
                [(PathVariable, Folder.Path), .. ChildTest.Temporary(Folder.Path)]
            );
            Assert.True(code == 0, text);
        }
        if (isAtTheMove)
        {
            store.Step = step =>
            {
                if (step == SaveStep.ComparedAgain)
                {
                    Task.Run(OtherAsync, Cancel).GetAwaiter().GetResult();
                }
            };
        }
        else
        {
            await OtherAsync();
        }

        var result = await SaveFromAsync(store, stamp);

        await HeldFiles.ReleasedAsync(Folder.Path);
        var other = File.ReadAllText(Folder.File("result"));
        if (isAtTheMove)
        {
            Is<SaveResult.Saved>(result);
            Assert.Contains(nameof(SaveError.Held), other, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(new SaveResult.Changed(false), result);
            Assert.Equal(Theirs, File.ReadAllText(FilePath));
        }
    }

    private Task<SaveResult> SaveFromAsync(
        LocalStore store,
        DatabaseStamp stamp,
        string text = "from the same version"
    ) => store.SaveAsync(Reference(store), new MockContent(text), stamp, Cancel);

    /// <summary>Lets another session act at two moments of a save.</summary>
    private sealed class Between : PassThroughTraits
    {
        internal Action? BeforeBackupGoes { get; init; }

        internal Action? BeforePrune { get; init; }

        public override void DeleteFile(string path, TimeSpan patience)
        {
            if (path.EndsWith(".kdbx", StringComparison.Ordinal))
            {
                BeforeBackupGoes?.Invoke();
            }
            base.DeleteFile(path, patience);
        }

        public override void FlushFolder(string folder)
        {
            // The folder of the database is flushed last, right before the older backups go.
            if (Path.GetFileName(folder) == "home")
            {
                BeforePrune?.Invoke();
            }
            base.FlushFolder(folder);
        }
    }

    private static LocalStore Store(string folder) =>
        StoreAt(Path.Combine(folder, "data", "backups"));
}
