using QKeyhold.Core.Databases;
using QKeyhold.Core.Storage;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// What each ending of a save does to the recovery file and to the files that saves left, for an edit before
/// the save and for one during it.
/// </summary>
public sealed class RecoveryEndingTests : RecoveryTest
{
    public static TheoryData<string, bool, bool> Endings =>
        new MatrixTheoryData<string, bool, bool>(
            ["Saved", "KeptAside", "Unknown", "UnknownLeft", "Failed", "Changed", "Canceled"],
            [false, true],
            [false, true]
        );

    /// <summary>Only a version in place makes the file needless, and only one with every edit.</summary>
    [Theory]
    [MemberData(nameof(Endings))]
    public async Task The_file_goes_only_with_a_save_that_has_every_edit(
        string ending,
        bool isEditedMeanwhile,
        bool isLocked
    )
    {
        await CreateAsync();
        var store = new EndingStore(Store, Folder.Path, ending);
        var session = await EditAsync(Services with { Store = store }, "one");
        store.Meanwhile = () =>
        {
            if (isEditedMeanwhile)
            {
                AddEntry(session, "two");
                Assert.Equal(RecoveryResult.Written, session.WriteRecovery(Cancel));
            }
        };

        try
        {
            await session.SaveAsync(false, Cancel);
        }
        catch (OperationCanceledException)
        {
            Assert.Equal("Canceled", ending);
        }

        var isComplete = ending == "Saved" && !isEditedMeanwhile;
        Assert.Equal(isComplete ? 0 : 1, Files().Length);
        Assert.Equal(!isComplete, session.NeedsRecovery);
        if (isLocked)
        {
            Assert.Equal(
                isComplete ? new LockResult.Complete() : new LockResult.Kept(),
                await session.LockAsync()
            );
        }
        session.Dispose();
        Assert.Equal(isComplete ? 0 : 1, Files().Length);
    }

    /// <summary>
    /// A file beside the database goes once the session has saved again. Until then it can be the only one
    /// with the edits.
    /// </summary>
    [Theory]
    [InlineData("KeptAside", false)]
    [InlineData("UnknownLeft", false)]
    [InlineData("KeptAside", true)]
    [InlineData("UnknownLeft", true)]
    public async Task What_a_save_left_goes_after_the_next_one(string ending, bool isChanged)
    {
        await CreateAsync();
        var store = new EndingStore(Store, Folder.Path, ending);
        using var session = await EditAsync(Services with { Store = store }, "one");
        await session.SaveAsync(false, Cancel);
        Assert.True(File.Exists(store.Left));
        if (isChanged)
        {
            // Another program used the file. Nobody knows what for.
            File.AppendAllText(store.Left, "mock");
        }
        store.Ending = "Failed";
        await session.SaveAsync(false, Cancel);
        Assert.True(File.Exists(store.Left));

        store.Ending = "Saved";
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));

        Assert.Equal(isChanged, File.Exists(store.Left));
        Assert.Empty(Files());
    }

    /// <summary>
    /// The drive came back under another number and without the database: the state of the last save never
    /// becomes known. The edits are not trapped in the session.
    /// </summary>
    [Fact]
    public async Task A_save_that_never_becomes_known_leaves_the_way_to_a_copy()
    {
        await CreateAsync();
        var store = new EndingStore(Store, Folder.Path, "Unknown") { IsNeverKnown = true };
        using var session = await EditAsync(Services with { Store = store }, "one");
        Assert.IsType<SaveResult.Unknown>(await session.SaveAsync(false, Cancel));
        store.Ending = "Saved";
        for (var i = 0; i < 3; i++)
        {
            Assert.IsType<SaveResult.Unknown>(await session.SaveAsync(false, Cancel));
        }
        Assert.Single(Files());
        var copy = Folder.File("copy.kdbx");

        Assert.IsType<SaveResult.Saved>(
            await session.SaveCopyAsync(Store.Refer(copy, Folder.Path), false, Cancel)
        );

        using var opened = await OpenAsync(at: Store.Refer(copy, Folder.Path));
        Assert.Equal(["one"], Titles(opened));
        Assert.Empty(Files());
    }

    /// <summary>A store whose saves have an ending of the test, with a file of the new version if it says so.</summary>
    private sealed class EndingStore(LocalStore store, string folder, string ending)
        : PassThroughStore(store)
    {
        internal string Ending { get; set; } = ending;
        internal Action? Meanwhile { get; set; }
        internal bool IsNeverKnown { get; init; }
        internal string Left { get; private set; } = "";

        public override async Task<VersionResult> LookAsync(
            DatabaseReference database,
            IReadOnlyList<DatabaseStamp> versions,
            CancellationToken cancel
        ) =>
            IsNeverKnown
                ? new VersionResult.Unreadable()
                : await base.LookAsync(database, versions, cancel);

        public override async Task<SaveResult> SaveAsync(
            DatabaseReference database,
            IStoredContent content,
            DatabaseStamp? basedOn,
            CancellationToken cancel
        )
        {
            if (Ending == "Saved" || basedOn is null)
            {
                var made = await base.SaveAsync(database, content, basedOn, cancel);
                Meanwhile?.Invoke();
                return made;
            }
            Left = Path.Combine(folder, "qkeyhold-unsaved-0123456789abcdef.kdbx");
            if (Ending is "Failed" or "Changed" or "Canceled")
            {
                using var nowhere = new MemoryStream();
                content.Write(nowhere, cancel);
                nowhere.Position = 0;
                Assert.Null(await content.CheckAsync(nowhere, cancel));
                Meanwhile?.Invoke();
                return Ending switch
                {
                    "Failed" => new SaveResult.Failed(SaveError.Failed),
                    "Changed" => new SaveResult.Changed(false),
                    _ => throw new OperationCanceledException(),
                };
            }
            var file = store.Refer(Left, folder);
            var saved = (SaveResult.Saved)await base.SaveAsync(file, content, null, cancel);
            Meanwhile?.Invoke();
            return Ending switch
            {
                "KeptAside" => new SaveResult.KeptAside(file, saved.Stamp),
                "UnknownLeft" => new SaveResult.Unknown(saved.Stamp, file),
                _ => new SaveResult.Unknown(saved.Stamp, null),
            };
        }
    }
}
