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
}
