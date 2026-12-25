using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>A file is called written only when it opens again under the same limits.</summary>
public sealed class WriteLimitTests
{
    /// <summary>What this program could not open again is not finished.</summary>
    [Fact]
    public void Content_beyond_the_limits_of_the_reader_is_refused()
    {
        using var database = Fixture.Open("keepass-41-aes-aeskdf-password.kdbx", Fixture.Password);
        foreach (
            var limits in (KdbxLimits[])
                [
                    new() { ExpandedBytes = 10_000 },
                    new() { Elements = 100 },
                    new() { Depth = 5 },
                    new() { Objects = 3 },
                    new() { StepBytes = 10 },
                ]
        )
        {
            Assert.Equal(WriteError.TooLarge, Saved.Refusal(database, Mock.Writer(limits)));
        }
    }

    /// <summary>The editor lets none in, so the writer is the second check.</summary>
    [Theory]
    [InlineData("\0")]
    [InlineData("a\u001b")]
    [InlineData("\ufffe")]
    public void A_text_the_format_cannot_store_is_refused(string text)
    {
        RefusesText(text);
    }

    /// <summary>An attribute cannot hold the text: it is stored as UTF-8.</summary>
    [Fact]
    public void Half_a_character_is_refused() => RefusesText("a\ud800b");

    private static void RefusesText(string text)
    {
        using var database = Mock.New();
        database.Root.Group.Notes = text;

        Assert.Equal(WriteError.InvalidText, Saved.Refusal(database));
    }

    /// <summary>The lists the reader counts, one over the limit and at it.</summary>
    [Fact]
    public void Lists_are_no_longer_than_the_reader_takes()
    {
        const int Most = 20;
        var limits = new KdbxLimits { Objects = Most };
        foreach (var count in (int[])[Most, Most + 1])
        {
            foreach (
                var fill in (Action<KdbxDatabase>[])
                    [
                        database =>
                            (database.Root.DeletedObjects = new()).ItemList.AddRange(
                                Many(count, () => new KdbxDeletedObject { Id = Guid.NewGuid() })
                            ),
                        database =>
                            (database.Meta.CustomIcons = new()).ItemList.AddRange(
                                Many(count, () => new KdbxIcon { Id = Guid.NewGuid() })
                            ),
                        database =>
                            (database.Meta.CustomData = new()).ItemList.AddRange(
                                Many(count, () => new KdbxCustomData { Key = "a" })
                            ),
                        database =>
                            (database.Root.Group.CustomData = new()).ItemList.AddRange(
                                Many(count, () => new KdbxCustomData { Key = "a" })
                            ),
                    ]
            )
            {
                using var database = Mock.New();
                fill(database);
                Assert.Equal(count <= Most, Saved.Fits(database, limits));
            }
        }

        static T[] Many<T>(int count, Func<T> create) =>
            [.. Enumerable.Range(0, count).Select(_ => create())];
    }

    /// <summary>
    /// For each limit the least value under which the writer accepts is one under which the reader opens
    /// the file. Versions share their texts in memory, and in the file each has its own.
    /// </summary>
    [Theory]
    [MemberData(nameof(DatabasesAndLimits))]
    public void Written_means_that_the_reader_takes_it_under_the_same_limits(
        string name,
        string limit
    )
    {
        using var database = name switch
        {
            "versions" => ManyVersions(),
            "full" => MockDocument.Open(FullDocument.File("")),
            _ => Fixture.Open("keepass-41-aes-aeskdf-password.kdbx", Fixture.Password),
        };
        var (enough, limits) = _limits[limit];
        Least(database, enough, limits);
    }

    /// <summary>A test for each pair: one for all takes too long on a busy computer.</summary>
    public static TheoryData<string, string> DatabasesAndLimits()
    {
        var data = new TheoryData<string, string>();
        foreach (var name in (string[])["versions", "full", "client"])
        {
            foreach (var limit in _limits.Keys)
            {
                data.Add(name, limit);
            }
        }
        return data;
    }

    private static readonly Dictionary<
        string,
        (long Enough, Func<long, KdbxLimits> Limits)
    > _limits = new()
    {
        ["retained"] = (4_000_000, most => new KdbxLimits { RetainedBytes = most }),
        ["expanded"] = (4_000_000, most => new KdbxLimits { ExpandedBytes = most }),
        ["header bytes"] = (100_000, most => new KdbxLimits { HeaderBytes = (int)most }),
        ["header fields"] = (100, most => new KdbxLimits { HeaderFields = (int)most }),
        ["dictionary"] = (100, most => new KdbxLimits { DictionaryItems = (int)most }),
        ["elements"] = (10_000, most => new KdbxLimits { Elements = (int)most }),
        ["depth"] = (256, most => new KdbxLimits { Depth = (int)most }),
        ["objects"] = (10_000, most => new KdbxLimits { Objects = (int)most }),
    };

    private static KdbxDatabase ManyVersions()
    {
        var many = Mock.New();
        var editor = Mock.Editor(many);
        var entry = editor.AddEntry(many.Root.Group, draft =>
        {
            draft.Tags = new string('t', 10_000);
            Mock.Set(draft, "Password", new string('p', 30_000), true);
        });
        Mock.Attach(editor, entry, "a", new byte[70_000]);
        editor.SetHistoryLimits(-1, -1);
        for (var i = 0; i < 20; i++)
        {
            Mock.Set(editor, entry, "Title", $"{i}");
        }
        return many;
    }

    /// <summary>
    /// Searches the least limit the writer accepts, and opens the file under each one it accepted. Under
    /// the next lower one the reader refuses the file, so the writer refuses nothing without need.
    /// </summary>
    private static void Least(KdbxDatabase database, long enough, Func<long, KdbxLimits> limits)
    {
        var (refused, taken) = (0L, enough);
        Assert.True(Saved.Fits(database, limits(taken)));
        while (taken - refused > 1)
        {
            var middle = (taken + refused) / 2;
            if (Saved.Fits(database, limits(middle)))
            {
                taken = middle;
            }
            else
            {
                refused = middle;
            }
        }
        using var credentials = Fixture.Credentials(Fixture.Password);
        Assert.Equal(
            new OpenResult.Refused(DatabaseError.TooLarge),
            Fixture.Open(Saved.File(database), credentials, new KdbxReader(limits(taken - 1)))
        );
    }

    /// <summary>
    /// The parser takes a tag in one step, and the references for some characters make it longer than it
    /// was in the file.
    /// </summary>
    [Fact]
    public void A_tag_is_no_longer_than_the_parser_takes()
    {
        const int Step = 400_000;
        var limits = new KdbxLimits { StepBytes = Step };
        var seen = new HashSet<bool>();
        foreach (var length in (int[])[10_000, 60_000, 66_000, 80_000, 100_000, 300_000])
        {
            seen.Add(Fits(length));
        }
        Assert.Equal(2, seen.Count);

        bool Fits(int length)
        {
            using var database = MockDocument.Open(
                MockFile.Version4(MockFile.Wrap($"<Mock a='{new string('>', length)}'/>"))
            );
            return Saved.Fits(database, limits);
        }
    }
}
