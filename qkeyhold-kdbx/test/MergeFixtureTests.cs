using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>Merges files of real clients.</summary>
public sealed class MergeFixtureTests : MergeTest
{
    /// <summary>The files of KeePass that KeePassXC opened, gave a group with an entry, and saved.</summary>
    public static TheoryData<string> Pairs =>
        [
            .. Fixture
                .Names.Where(name => name.StartsWith("keepassxc-", StringComparison.Ordinal))
                .Select(name => name["keepassxc-".Length..])
                .Where(name => name.EndsWith("-password.kdbx", StringComparison.Ordinal)),
        ];

    /// <summary>
    /// KeePassXC writes every other entry in a form of its own: empty fields, separators of tags, the
    /// standard icon, marks for protection and items of custom data. None of it is a change.
    /// </summary>
    [Theory]
    [MemberData(nameof(Pairs))]
    public void Another_client_changes_only_what_its_user_did(string name)
    {
        var open = Keep(Fixture.Open($"keepass-{name}", Fixture.Password));
        var other = Keep(Fixture.Open($"keepassxc-{name}", Fixture.Password));

        Assert.Equal("Added group Other!, Added entry Other!", Describe(Keep(Plan(open, other))));
        Assert.Equal("Added group Open, Added entry Open", Describe(Keep(Plan(other, open))));
    }

    /// <summary>
    /// KeePassKit dates the last move of everything by the opening. What was done in the original before that
    /// holds.
    /// </summary>
    [Theory]
    [InlineData("31-aes-aeskdf")]
    [InlineData("40-aes-argon2d")]
    [InlineData("41-aes-argon2id")]
    public void A_copy_that_KeePassKit_opened_undoes_nothing(string settings)
    {
        foreach (var isTurned in (bool[])[false, true])
        {
            var original = Open(
                Keep(Fixture.Open($"keepass-{settings}-password.kdbx", Fixture.Password))
            );
            var copy = Open(
                Keep(Fixture.Open($"keepasskit-{settings}-password.kdbx", Fixture.Password))
            );
            var (nested, deeper) = (original.Root.Groups[0], original.Root.Groups[0].Groups[0]);
            var (empty, bin) = (original.Root.Groups[1], original.Root.Groups[2]);
            var (deleted, thrown) = (original.Root.Entries[1], original.Root.Entries[0]);
            var restored = bin.Entries[0];
            // The day after the original was made, before the opening.
            Clock.Now = original.Root.Times!.Modified!.Value.AddDays(1);
            original.Editor.Delete(deleted);
            original.Editor.Recycle(thrown, "Bin");
            original.Editor.Move(restored, nested);
            original.Editor.Move(deeper, empty);
            var (open, other) = isTurned ? (copy, original) : (original, copy);

            Assert.Equal(
                MergeOutcome.Applied,
                Keep(Plan(open.Database, other.Database)).Apply(() => { }, Cancel)
            );

            Assert.Null(open.Find(deleted));
            Assert.Equal(bin.Id, open.Parent(thrown).Id);
            Assert.Equal(nested.Id, open.Parent(restored).Id);
            Assert.Equal(empty.Id, open.Parent(deeper).Id);
        }
    }

    /// <summary>In KDBX 4 it dates the settings by the opening too.</summary>
    [Theory]
    [InlineData("40-aes-argon2d")]
    [InlineData("41-aes-argon2id")]
    public void A_copy_that_KeePassKit_opened_undoes_no_setting(string settings)
    {
        foreach (var isTurned in (bool[])[false, true])
        {
            var original = Open(
                Keep(Fixture.Open($"keepass-{settings}-password.kdbx", Fixture.Password))
            );
            var copy = Keep(Fixture.Open($"keepasskit-{settings}-password.kdbx", Fixture.Password));
            Clock.Now = original.Root.Times!.Modified!.Value.AddDays(1);
            original.Editor.SetHistoryLimits(3, -1);
            Assert.True(copy.Meta.SettingsChanged > original.Database.Meta.SettingsChanged);
            Assert.NotEqual(3, copy.Meta.HistoryMaxItems);

            var now = original.Database;
            for (var i = 0; i < 2; i++)
            {
                var (open, other) = isTurned ? (Open(copy).Database, now) : (now, copy);
                Assert.Equal(
                    MergeOutcome.Applied,
                    Keep(Plan(open, other)).Apply(() => { }, Cancel)
                );
                Assert.Equal(3, open.Meta.HistoryMaxItems);
                now = open;
            }
        }
    }
}
