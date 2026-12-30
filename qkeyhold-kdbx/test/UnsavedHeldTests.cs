using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>What a look tells of the recovery files that other sessions of the process have.</summary>
public sealed class UnsavedHeldTests : RecoveryTest
{
    /// <summary>Two windows with one database. The look changes nothing for the first one.</summary>
    [Theory]
    [InlineData("save")]
    [InlineData("lock")]
    [InlineData("discard")]
    public async Task The_edits_of_another_session_are_reported_and_stay_its_own(string end)
    {
        await CreateAsync();
        using var owner = await EditAsync(titles: "one");
        using var session = await OpenAsync();
        var opened = Reader.Opened;
        var before = File.ReadAllBytes(Assert.Single(Files()));

        using var found = await UnsavedVersions.FindAsync(session, Cancel).Bounded();

        Assert.Empty(found.Versions);
        var other = Assert.Single(found.Skipped);
        Assert.Equal(SkipReason.OtherSession, other.Reason);
        Assert.NotNull(other.Written);
        // Its content is not decrypted.
        Assert.Equal(opened, Reader.Opened);
        Assert.Equal(before, File.ReadAllBytes(Assert.Single(Files())));
        AddEntry(owner, "two");
        Assert.Equal(RecoveryResult.Written, owner.WriteRecovery(Cancel));
        switch (end)
        {
            case "save":
                Assert.IsType<SaveResult.Saved>(await owner.SaveAsync(false, Cancel));
                Assert.Empty(Everything());
                break;
            case "lock":
                Assert.IsType<LockResult.Kept>(await owner.LockAsync().Bounded());
                Assert.Equal(["one", "two"], Assert.Single(await FindAsync()));
                break;
            default:
                Assert.True(await owner.DiscardAsync().Bounded());
                Assert.Empty(Everything());
                break;
        }
    }

    [Fact]
    public async Task The_edits_of_another_database_are_not_reported()
    {
        await CreateAsync();
        var otherPath = Folder.File("other.kdbx");
        await CreateAsync(otherPath);
        using var owner = await OpenAsync(at: Store.Refer(otherPath, Folder.Path));
        AddEntry(owner, "one");
        Assert.Equal(RecoveryResult.Written, owner.WriteRecovery(Cancel));
        using var session = await OpenAsync();

        Assert.Empty(await SkippedAsync(session));
    }

    [Fact]
    public async Task Edits_with_another_key_are_not_reported()
    {
        await CreateAsync();
        using var owner = await EditAsync(titles: "one");
        using var session = await OpenAsync();
        using (var other = new SecretText(Other))
        {
            var changed = await session.ChangeKeyAsync(other, null, null, false, Cancel);
            Assert.IsType<SaveResult.Saved>(Assert.IsType<KeyChangeResult.Done>(changed).Save);
        }

        Assert.Empty(await SkippedAsync(session));
    }

    /// <summary>One it wrote, one it found and still offers, and one it was recovered from.</summary>
    [Fact]
    public async Task A_session_is_not_told_of_its_own_files()
    {
        await CreateAsync();
        using var owner = await EditAsync(titles: "one");
        Assert.Empty(await SkippedAsync(owner));
        await owner.LockAsync().Bounded();
        using var session = await OpenAsync();
        using var version = await OneAsync(session);

        Assert.Empty(await SkippedAsync(session));

        using var next = await OpenAsync();
        Assert.Equal([SkipReason.OtherSession], await SkippedAsync(next));
        using var recovered = Opened(await UnsavedVersions.OpenAsync(session, version, Cancel));
        Assert.Empty(await SkippedAsync(recovered));
        Assert.Equal([SkipReason.OtherSession], await SkippedAsync(session));
    }

    /// <summary>A program holds the first file, so the write takes another name.</summary>
    [Fact]
    public async Task A_file_that_got_another_name_is_still_its_own()
    {
        await CreateAsync();
        string? held = null;
        var os = new HookedTraits
        {
            BeforeMove = (_, target) =>
            {
                if (target == held)
                {
                    throw PassThroughTraits.Held();
                }
            },
        };
        using var owner = await EditAsync(With(os), "one");
        held = Assert.Single(Files());
        AddEntry(owner, "two");
        Assert.Equal(RecoveryResult.Written, owner.WriteRecovery(Cancel));
        Assert.Contains(Files(), path => path != held);

        Assert.Empty(await SkippedAsync(owner));
    }

    /// <summary>Another window has the edits that this file came from, and the user opened the file.</summary>
    [Fact]
    public async Task The_opened_file_of_another_session_is_no_version_of_itself()
    {
        await CreateAsync();
        using var owner = await EditAsync(titles: "one");
        using var session = await OpenAsync(at: Store.Refer(Assert.Single(Files()), Folder.Path));

        Assert.Empty(await SkippedAsync(session));
    }

    /// <summary>The owner acts while the start of its file is open.</summary>
    [Theory]
    [InlineData("replace")]
    [InlineData("replace refused")]
    [InlineData("discard")]
    [InlineData("release")]
    public async Task The_owner_goes_on_during_the_look(string step)
    {
        await CreateAsync();
        var os = new HookedTraits();
        using var owner = await EditAsync(With(os), "one");
        if (step == "replace refused")
        {
            // As on Windows, where the look has the file open. The new one gets another name.
            var held = Assert.Single(Files());
            os.BeforeMove = (_, target) =>
            {
                if (target == held)
                {
                    throw PassThroughTraits.Held();
                }
            };
            step = "replace";
        }
        using var session = await OpenAsync();
        RecoveryResult? written = null;
        Task<bool>? discarded = null;
        Reader.BeforeFits = () =>
        {
            Reader.BeforeFits = null;
            switch (step)
            {
                case "replace":
                    AddEntry(owner, "two");
                    written = owner.WriteRecovery(Cancel);
                    break;
                case "discard":
                    discarded = owner.DiscardAsync();
                    break;
                default:
                    owner.Dispose();
                    break;
            }
        };

        using var found = await RingAsync(UnsavedVersions.FindAsync(session, Cancel));

        Assert.Equal(
            step == "replace" ? [SkipReason.OtherSession] : [],
            found.Skipped.Select(each => each.Reason)
        );
        Assert.Equal(step == "release" ? 1 : 0, found.Versions.Count);
        Assert.Equal(step == "replace" ? RecoveryResult.Written : null, written);
        Assert.True(discarded is null || await discarded.Bounded());
        Assert.Equal(step == "discard" ? 0 : 1, Files().Length);
    }

    /// <summary>The owner has written the next file, under another name, when the look opens the first.</summary>
    [Fact]
    public async Task A_file_that_moved_before_the_look_opens_it_is_found()
    {
        await CreateAsync();
        var os = new HookedTraits();
        using var owner = await EditAsync(With(os), "one");
        using var session = await OpenAsync();
        var first = Assert.Single(Files());
        os.BeforeMove = (_, target) =>
        {
            if (target == first)
            {
                throw PassThroughTraits.Held();
            }
        };
        os.BeforeOpen = path =>
        {
            if (path == first)
            {
                os.BeforeOpen = null;
                AddEntry(owner, "two");
                Assert.Equal(RecoveryResult.Written, owner.WriteRecovery(Cancel));
                Assert.NotEqual(first, Assert.Single(Files()));
            }
        };

        using var found = await RingAsync(UnsavedVersions.FindAsync(session, Cancel));

        Assert.Null(os.BeforeOpen);
        Assert.Equal([SkipReason.OtherSession], found.Skipped.Select(each => each.Reason));
    }

    /// <summary>The file can go, or be held by a program, before it is opened.</summary>
    [Theory]
    [InlineData("gone")]
    [InlineData("held once")]
    [InlineData("held")]
    [InlineData("refused once")]
    [InlineData("failed")]
    public async Task A_file_of_another_session_that_does_not_open(string what)
    {
        await CreateAsync();
        var os = new HookedTraits();
        using var owner = await EditAsync(With(os), "one");
        var file = Assert.Single(Files());
        // As on Windows, where a file that is being deleted refuses the access.
        var any = new HookedTraits { Holds = _ => true };
        using var session = await OpenAsync(services: what == "refused once" ? With(any) : null);
        os.BeforeOpen = path =>
        {
            if (path != file)
            {
                return;
            }
            switch (what)
            {
                case "gone":
                    File.Delete(file);
                    break;
                case "refused once":
                    os.BeforeOpen = null;
                    throw new UnauthorizedAccessException("mock");
                case "failed":
                    throw new IOException("mock");
                default:
                    os.BeforeOpen = what == "held" ? os.BeforeOpen : null;
                    throw PassThroughTraits.Held();
            }
        };

        using var found = await RingAsync(UnsavedVersions.FindAsync(session, Cancel));

        Assert.Empty(found.Versions);
        SkipReason[] expected = what switch
        {
            "gone" => [],
            "held once" or "refused once" => [SkipReason.OtherSession],
            "held" => [SkipReason.InUse],
            _ => [SkipReason.Unreadable],
        };
        Assert.Equal(expected, found.Skipped.Select(each => each.Reason));
        // The owner sees that its file is gone.
        os.BeforeOpen = null;
        Assert.Equal(
            what == "gone" ? RecoveryResult.Written : RecoveryResult.NotNeeded,
            owner.WriteRecovery(Cancel)
        );
    }

    /// <summary>Another window opens an ended session's file while this one looks.</summary>
    [Fact]
    public async Task A_file_that_is_just_being_taken_is_looked_at_again()
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        var session = await OpenAsync();
        Task<FoundVersions>? look = null;
        var os = new HookedTraits
        {
            BeforeOwnerOnly = path =>
            {
                if (path.EndsWith(".lock", StringComparison.Ordinal))
                {
#pragma warning disable CA2025 // Awaited below, before the dispose.
                    look ??= UnsavedVersions.FindAsync(session, Cancel);
#pragma warning restore CA2025
                }
            },
        };

        using var owner = Opened(await OpenOrphanAsync(services: With(os)));
        using var found = await RingAsync(look!);

        Assert.Empty(found.Versions);
        Assert.Equal(SkipReason.OtherSession, Assert.Single(found.Skipped).Reason);
        session.Dispose();
    }

    [Fact]
    public async Task A_cancel_ends_the_look_and_leaves_the_file_to_its_owner()
    {
        await CreateAsync();
        using var owner = await EditAsync(titles: "one");
        using var session = await OpenAsync();
        using var stop = new CancellationTokenSource();
        Reader.BeforeFits = stop.Cancel;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            UnsavedVersions.FindAsync(session, stop.Token)
        );

        Reader.BeforeFits = null;
        Assert.Equal([SkipReason.OtherSession], await SkippedAsync(session));
        Assert.IsType<SaveResult.Saved>(await owner.SaveAsync(false, Cancel));
        Assert.Empty(Everything());
    }

    /// <summary>An owner that takes a new name with each write does not keep the look busy.</summary>
    [Fact]
    public async Task A_look_after_files_that_move_has_an_end()
    {
        await CreateAsync();
        using var session = await OpenAsync();
        using var first = await EditAsync(titles: "one");
        List<DatabaseSession> owners = [first];
        // Each time one file goes and another one comes.
        Reader.BeforeFits = () =>
        {
            var hook = Reader.BeforeFits;
            Reader.BeforeFits = null;
            var next = OpenAsync().GetAwaiter().GetResult();
            AddEntry(next, "one");
            Assert.Equal(RecoveryResult.Written, next.WriteRecovery(Cancel));
            Assert.True(owners[^1].DiscardAsync().GetAwaiter().GetResult());
            owners.Add(next);
            Reader.BeforeFits = hook;
        };

        using var found = await RingAsync(UnsavedVersions.FindAsync(session, Cancel)).Bounded();

        Reader.BeforeFits = null;
        Assert.Empty(found.Versions);
        Assert.InRange(owners.Count, 3, UnsavedSearch.Rounds + 2);
        owners.ForEach(owner => owner.Dispose());
    }

    /// <summary>
    /// The start of the file of the other session is all that is read, so it counts for no limit and is told
    /// past each.
    /// </summary>
    [Fact]
    public async Task A_file_of_another_session_is_told_past_the_limit()
    {
        await CreateAsync();
        using var owner = await EditAsync(titles: "one");
        for (var i = 0; i < UnsavedSearch.MostFiles; i++)
        {
            File.Copy(FilePath, Path.Combine(RecoveryPath, $"{i:x32}.kdbx"));
        }
        using var session = await OpenAsync();
        // Reads nothing whole, for the sake of the time.
        Reader.Before = () => new OpenResult.Refused(DatabaseError.DamagedContent);

        var reasons = await SkippedAsync(session);

        Assert.Equal(UnsavedSearch.MostFiles, reasons.Count(each => each == SkipReason.Damaged));
        Assert.Equal(1, reasons.Count(each => each == SkipReason.OtherSession));
        Assert.Equal(UnsavedSearch.MostFiles + 1, reasons.Length);
    }
}
