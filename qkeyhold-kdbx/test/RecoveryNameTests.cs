using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>The names of the recovery files of one session while a program holds or deletes one.</summary>
public sealed class RecoveryNameTests : RecoveryTest
{
    /// <summary>A program holds the old file for longer than a rename waits.</summary>
    [Fact]
    public async Task The_newest_edits_get_another_name_when_the_file_is_held()
    {
        await CreateAsync();
        var os = new HookedTraits();
        var session = await EditAsync(With(os), "one");
        var held = Assert.Single(Files());
        AddEntry(session, "two");
        os.BeforeMove = (_, target) =>
        {
            if (target == held)
            {
                throw PassThroughTraits.Held();
            }
        };
        os.BeforeDelete = path =>
        {
            if (path == held)
            {
                throw PassThroughTraits.Held();
            }
        };

        Assert.Equal(RecoveryResult.Written, session.WriteRecovery(Cancel));
        AddEntry(session, "three");
        // It does not start a third file.
        Assert.Equal(new LockResult.Kept(), await session.LockAsync());

        Assert.Equal(2, Files().Length);
        Assert.Equal(
            [
                ["one", "two", "three"],
                ["one"],
            ],
            await FindAsync()
        );
    }

    /// <summary>The newest file is gone and cannot be written again, so an older one is what is left.</summary>
    [Fact]
    public async Task An_older_file_stays_while_the_newest_is_gone()
    {
        await CreateAsync();
        var os = new HookedTraits();
        var session = await EditAsync(With(os), "one");
        var held = Assert.Single(Files());
        AddEntry(session, "two");
        Action<string> refuse = path =>
        {
            if (path == held)
            {
                throw PassThroughTraits.Held();
            }
        };
        (os.BeforeMove, os.BeforeDelete) = ((_, target) => refuse(target), refuse);
        Assert.Equal(RecoveryResult.Written, session.WriteRecovery(Cancel));
        File.Delete(Assert.Single(Files(), path => path != held));
        (os.BeforeMove, os.BeforeDelete) = (null, null);
        Writer.Before = () => throw new IOException("mock");

        Assert.IsType<LockResult.KeptInPart>(await session.LockAsync());

        Writer.Before = null;
        Assert.Equal(["one"], Assert.Single(await FindAsync()));
    }

    /// <summary>Neither the old nor a new name is to be had.</summary>
    [Fact]
    public async Task Without_any_name_the_earlier_file_stays()
    {
        await CreateAsync();
        var os = new HookedTraits();
        var session = await EditAsync(With(os), "one");
        AddEntry(session, "two");
        os.BeforeMove = (_, _) => throw PassThroughTraits.Held();

        Assert.IsType<LockResult.KeptInPart>(await session.LockAsync());

        Assert.Equal(
            [
                ["one"],
            ],
            await FindAsync()
        );
        Assert.Single(Files());
    }
}
