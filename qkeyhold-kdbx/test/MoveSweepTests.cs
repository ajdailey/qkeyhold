using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Merging;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>When the times of the last moves count as those of an opening, and when as those of a user.</summary>
public sealed class MoveSweepTests : MergeTest
{
    private readonly KdbxEditor _editor;

    public MoveSweepTests()
    {
        At(0);
        _editor = Mock.Editor(Base, Clock);
    }

    /// <summary>Clients wrote these, so nothing in the test decides what a sweep looks like.</summary>
    [Theory]
    [InlineData("keepasskit-31-aes-aeskdf-password.kdbx", "2026-12-31T18:28:45Z")]
    [InlineData("keepasskit-40-aes-argon2d-password.kdbx", "2026-12-31T18:32:34Z")]
    [InlineData("keepasskit-41-aes-argon2id-password.kdbx", "2026-12-31T18:32:47Z")]
    [InlineData("keepasskit-new.kdbx", null)]
    [InlineData("keepass-31-aes-aeskdf-password.kdbx", null)]
    [InlineData("keepass-41-aes-argon2id-password.kdbx", null)]
    [InlineData("keepassxc-41-aes-argon2id-password.kdbx", null)]
    public void Files_of_clients_tell(string name, string? expected)
    {
        using var database = Fixture.Open(name, Fixture.Password);

        Assert.Equal(
            expected,
            $"{Found(database):yyyy-MM-dd'T'HH:mm:ss'Z'}" is { Length: > 0 } time ? time : null
        );
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(0, 3)]
    [InlineData(4, 60)]
    public void It_is_found_in_small_and_large_databases(int groups, int entries)
    {
        Fill(groups, entries);
        Sweep.Run(Base, Hour(5));

        Assert.Equal(Hour(5), Found(Base));
    }

    /// <summary>One item alone can have been moved by the user.</summary>
    [Fact]
    public void One_item_is_none()
    {
        Fill(0, 1);
        Sweep.Run(Base, Hour(5));

        Assert.Null(Found(Base));
    }

    [Fact]
    public void What_is_made_and_moved_afterwards_hides_nothing()
    {
        Fill(3, 90);
        Sweep.Run(Base, Hour(5));
        for (var hour = 6; hour < 30; hour++)
        {
            At(hour);
            var group = _editor.AddGroup(Base.Root.Group, $"New {hour}");
            Mock.Entry(_editor, group, ("Title", "New", false));
            _editor.Move(Base.Root.Group.Groups[0].Entries[0], group);
        }

        Assert.Equal(Hour(5), Found(Base));
        Sweep.Run(Base, Hour(40));
        Assert.Equal(Hour(40), Found(Base));
    }

    /// <summary>A clock that is behind gives a time before the items were made.</summary>
    [Fact]
    public void The_clock_of_the_sweep_can_be_wrong()
    {
        Fill(2, 4);
        Sweep.Run(Base, Hour(-9));

        Assert.Equal(Hour(-9), Found(Base));
    }

    /// <summary>Three of twenty, or one of four, are too many.</summary>
    [Theory]
    [InlineData(20, 2, true)]
    [InlineData(20, 3, false)]
    [InlineData(4, 0, true)]
    [InlineData(4, 1, false)]
    public void Few_can_have_an_earlier_move(int entries, int earlier, bool isSweep)
    {
        Fill(1, entries);
        Sweep.Run(Base, Hour(5));
        foreach (var entry in Base.Root.Group.Groups[0].Entries.Take(earlier))
        {
            entry.Times!.LocationChanged = Hour(4);
        }

        Assert.Equal(isSweep, Found(Base) is not null);
    }

    /// <summary>A client can move all that is marked at the same second.</summary>
    [Fact]
    public void Many_that_the_user_moved_into_one_group_are_none()
    {
        Fill(2, 40);
        At(5);
        var target = Base.Root.Group.Groups[0];
        foreach (var entry in Base.Root.Group.Groups[1].Entries.ToArray())
        {
            _editor.Move(entry, target);
        }
        Assert.Null(Found(Base));

        // Also when no other group is left, whose earlier time would show it.
        _editor.Delete(Base.Root.Group.Groups[1]);
        foreach (var entry in target.Entries.ToArray())
        {
            _editor.Move(entry, Base.Root.Group);
        }
        _editor.Delete(target);
        Assert.Null(Found(Base));
    }

    /// <summary>Each goes back to its own group, at the same second.</summary>
    [Fact]
    public void Many_that_the_user_restored_are_none()
    {
        Fill(3, 90);
        KdbxEntry[] entries = [.. Base.Root.Group.WithGroups().SelectMany(group => group.Entries)];
        At(4);
        foreach (var entry in entries)
        {
            _editor.Recycle(entry, "Bin");
        }
        At(5);
        foreach (var entry in entries)
        {
            _editor.Restore(entry);
            // As a save in KDBX 4.0 by another client.
            entry.PreviousParentGroup = null;
        }

        Assert.Null(Found(Base));
    }

    [Fact]
    public void An_import_is_none()
    {
        Fill(3, 30);

        Assert.Null(Found(Base));
    }

    /// <summary>The first is that of an older opening, which a client dated anew but for a few.</summary>
    [Fact]
    public void Of_two_the_larger_counts()
    {
        Fill(3, 60);
        Sweep.Run(Base, Hour(5));
        foreach (var entry in Base.Root.Group.Groups[0].Entries.Take(2))
        {
            entry.Times!.LocationChanged = Hour(4);
        }
        Mock.Entry(_editor, Base.Root.Group, ("Title", "Older", false)).Times!.LocationChanged =
            Hour(4);

        Assert.Equal(Hour(5), Found(Base));
    }

    private void Fill(int groups, int entries)
    {
        KdbxGroup[] targets =
        [
            .. Enumerable
                .Range(0, groups)
                .Select(i => _editor.AddGroup(Base.Root.Group, $"Group {i}")),
        ];
        for (var i = 0; i < entries; i++)
        {
            var target = groups == 0 ? Base.Root.Group : targets[i % groups];
            Mock.Entry(_editor, target, ("Title", $"Entry {i}", false));
        }
    }

    private static DateTime? Found(KdbxDatabase database) =>
        new SideIndex(database, database.Root.Group.Id!.Value, new IdComparer(), Cancel).SweptAt;
}
