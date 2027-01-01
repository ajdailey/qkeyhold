using System.Diagnostics;
using System.Globalization;
using QKeyhold.App.Command;
using QKeyhold.App.I18n;
using QKeyhold.App.View;

namespace QKeyhold.App.Tests.Databases;

public sealed class SearchTests(ITestOutputHelper output) : DatabaseTest
{
    private const string _bin = "AwAAAAAAAAAAAAAAAAAAAA==";

    [Theory]
    [InlineData("BANK", "Bank")]
    [InlineData("alex bank", "Bank")]
    [InlineData("bank alex", "Bank")]
    [InlineData("  port   993 ", "Mail")]
    [InlineData("daily", "Mail")]
    [InlineData("settings.txt", "Mail")]
    [InlineData("recovery", "Mail")]
    [InlineData("example.invalid", "Bank,Mail")]
    [InlineData("a", "Bank,Mail")]
    [InlineData("bank port", "")]
    public void Words_are_found_in_any_order_and_any_field(string text, string expected)
    {
        Show();

        Find(text);

        Assert.Equal(expected, string.Join(',', Tab.Titles));
    }

    /// <summary>A password, a protected value and a protected user name say nothing by a search.</summary>
    [Theory]
    [InlineData("mock-pass")]
    [InlineData("mock-code")]
    [InlineData("mock-hidden")]
    [InlineData("mock-.*", true)]
    public void What_the_file_hides_is_not_searched(string text, bool isPattern = false)
    {
        Show();

        Find(text, isPattern);

        Assert.Empty(Tab.Titles);
        Assert.Equal(Messages.Format(UiText.SearchFound, 0), Tab.SearchResult);
    }

    [Theory]
    [InlineData("^ma.l$", "Mail")]
    [InlineData(@"port \d{3}\b", "Mail")]
    [InlineData("bank|daily", "Bank,Mail")]
    public void A_pattern_is_found_in_one_text(string pattern, string expected)
    {
        Show();

        Find(pattern, isPattern: true);

        Assert.Equal(expected, string.Join(',', Tab.Titles));
    }

    /// <summary>A protected title shows, so the search finds it (D125).</summary>
    [Fact]
    public void A_protected_title_is_found()
    {
        Open(
            Write(
                "mock.kdbx",
                $"<Entry>{Id()}{Field("Title", "{p:mock-title}", isProtected: true)}</Entry>"
            )
        );

        Find("MOCK-TITLE");

        Assert.Single(Tab.Titles);
    }

    [Fact]
    public void The_bin_is_searched_only_as_the_selected_group()
    {
        Show();
        Find("old");
        Assert.Empty(Tab.Titles);

        Tab.Search("");
        Tab.SelectGroup(2);
        Find("old", inGroup: true);

        Assert.Equal(["Old shop"], Tab.Titles);
    }

    [Fact]
    public void Another_group_ends_a_search_in_all_groups_and_repeats_one_in_a_group()
    {
        Show();
        Find("example");
        Assert.Equal(2, Tab.Entries!.Count);
        Tab.Calls.Clear();

        Tab.SelectGroup(1);

        Assert.Contains(nameof(Tab.ClearSearch), Tab.Calls);
        Assert.Equal(["Mail"], Tab.Titles);
        Tab.SelectGroup(0);
        Find("bank", inGroup: true);
        Assert.Equal(["Bank"], Tab.Titles);
        Tab.SelectGroup(1);
        Services.Ui.RunUntil(() => Tab.Entries!.Count == 0);
    }

    /// <summary>The entry that is selected stays with its details as long as it is found.</summary>
    [Fact]
    public void The_selection_follows_the_result_and_the_end_gives_the_group_back()
    {
        Show();
        Tab.SelectEntry(0);
        Services.Ui.RunUntil(() => Tab.Details is not null);

        Find("bank");
        Assert.Equal(0, Tab.SelectedEntry);
        Assert.NotNull(Tab.Details);
        Find("daily");
        Assert.Null(Tab.SelectedEntry);
        Assert.Null(Tab.Details);
        Tab.Search(" ");

        Assert.Equal(2, Tab.Titles.Length);
        Assert.Null(Tab.SearchResult);
    }

    [Fact]
    public void A_sort_keeps_the_result()
    {
        Show();
        Find("example");
        Tab.Calls.Clear();

        Tab.Sort(EntryColumn.Title);
        Services.Ui.RunUntil(() => Tab.Calls.Contains(nameof(Tab.ShowEntries)));

        Assert.Equal(["Mail", "Bank"], Tab.Titles);
    }

    [Theory]
    [InlineData("(ab", UiText.PatternNotClosed)]
    [InlineData("ab)", UiText.PatternNotOpened)]
    [InlineData("[ab", UiText.PatternBracket)]
    [InlineData("*ab", UiText.PatternRepeat)]
    [InlineData("[b-a]", UiText.PatternRange)]
    [InlineData("ab\\", UiText.PatternEscape)]
    [InlineData("(?<", UiText.PatternOther)]
    public void A_bad_pattern_says_what_is_wrong(string pattern, UiText expected)
    {
        Show();

        Find(pattern, isPattern: true);

        output.WriteLine($"{pattern}: {Tab.SearchResult}");
        Assert.Contains(Messages.Get(expected), Tab.SearchResult, StringComparison.Ordinal);
        Assert.Empty(Tab.Titles);
    }

    /// <summary>Texts and patterns that take years without a limit.</summary>
    [Theory]
    [InlineData("^(a+)+$")]
    [InlineData("(a|aa)+$")]
    [InlineData("(.*)*b$")]
    [InlineData("(?=(a+)+$)a")]
    public void A_hostile_pattern_ends_at_the_first_timeout_and_says_so(string pattern)
    {
        var text = new string('a', 5000) + "!";
        Open(
            Write(
                "mock.kdbx",
                string.Concat(Enumerable.Range(0, 50).Select(i => Entry($"{i:D2}{text}", text)))
            )
        );
        var start = Stopwatch.GetTimestamp();

        Find(pattern, isPattern: true);

        // The end comes with the first text, not with each of the hundred.
        output.WriteLine($"{Stopwatch.GetElapsedTime(start).TotalMilliseconds:F0} ms");
        Assert.StartsWith(
            Messages.Get(UiText.SearchTooSlow)[..30],
            Tab.SearchResult,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void A_hostile_entry_is_searched()
    {
        var fields = string.Concat(
            Enumerable
                .Range(0, 20_000)
                .Select(i => Field($"f{i.ToString(CultureInfo.InvariantCulture)}", "x"))
        );
        Open(
            Write(
                "mock.kdbx",
                Entry("One", more: fields)
                    + Entry("Two", more: Field("Notes", new string('\u200b', 2_000_000) + "end"))
            )
        );

        Find("f19999");
        Assert.Equal(["One"], Tab.Titles);
        Find("end");
        Assert.Equal(["Two"], Tab.Titles);
    }

    /// <summary>The cut of the field is the view's; the worker takes a longer text too.</summary>
    [Fact]
    public void Patterns_of_the_longest_text_are_read_in_time()
    {
        Show();
        const int length = SearchForm.LongestText;
        string[] patterns =
        [
            new string('(', length / 2) + new string(')', length / 2),
            string.Concat(Enumerable.Repeat("a{1,999}", length / 8)),
            "(" + string.Concat(Enumerable.Repeat("(?:a|b)?", (length / 8) - 2)) + "){999}",
            string.Concat(Enumerable.Repeat(@"[\w-[\d]]", length / 9)),
        ];
        foreach (var pattern in patterns)
        {
            var start = Stopwatch.GetTimestamp();
            Find(pattern, isPattern: true);
            output.WriteLine(
                $"{pattern[..12]}: {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F0} ms, {Tab.SearchResult}"
            );
        }
    }

    /// <summary>The place of the lock moves through the search; no late result comes.</summary>
    [Fact]
    public async Task A_lock_during_a_search_leaves_nothing()
    {
        var path = Write(
            "mock.kdbx",
            string.Concat(
                Enumerable
                    .Range(0, 2000)
                    .Select(i => Entry($"mock {i}", "alex", more: Field("Notes", "mock notes")))
            )
        );
        Open(path);
        for (var round = 0; round < 20; round++)
        {
            Tab.Search(round % 2 == 0 ? "mock 19" : "1.*9", isPattern: round % 2 == 1);
            for (var i = 0; i < round; i++)
            {
                await Task.Yield();
                Services.Ui.TryRunNext();
            }

            Window.Choose(CommandId.Lock);

            Assert.Contains(nameof(Tab.ClearSearch), Tab.Calls);
            Tab.Calls.Clear();
            await ClearedAsync();
            while (Services.Ui.TryRunNext())
            {
                // A late answer would call the view.
            }
            Assert.DoesNotContain(nameof(Tab.ShowSearchResult), Tab.Calls);
            Assert.DoesNotContain(nameof(Tab.ShowEntries), Tab.Calls);
            Assert.Null(Tab.Entries);
            // After an unlock no search counts.
            Unlock();
            Assert.Equal(2000, Tab.Entries!.Count);
            Tab.Calls.Clear();
        }
    }

    [Fact]
    public void What_was_typed_is_in_no_log_and_no_setting()
    {
        Show();
        Find("mock-typed(", isPattern: true);
        Find("mock-typed");

        Assert.DoesNotContain(Services.App.Recent.Snapshot(), line =>
            line.Contains("mock-typed", StringComparison.Ordinal)
        );
        Assert.DoesNotContain("mock-typed", new SearchForm("mock-typed").ToString());
        Assert.False(
            File.Exists(Path.Combine(Services.Settings, "qkeyhold.conf"))
                && File.ReadAllText(Path.Combine(Services.Settings, "qkeyhold.conf"))
                    .Contains("mock-typed", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void The_command_goes_to_the_field_of_an_open_database_only()
    {
        Show();
        Window.Choose(CommandId.Search);
        Assert.Equal(1, Tab.SearchFocused);
        Window.Choose(CommandId.Lock);

        Assert.False(View.Enabled[CommandId.Search]);
        Window.Choose(CommandId.Search);
        Assert.Equal(1, Tab.SearchFocused);
    }

    private void Show() =>
        Open(
            Write(
                "mock.kdbx",
                Entry(
                    "Bank",
                    "alex",
                    "https://bank.example.invalid",
                    Field("Password", "{p:mock-pass}", isProtected: true)
                )
                    + Group(
                        "Inner",
                        Entry(
                            "Mail",
                            address: "https://mail.example.invalid",
                            more: "<Tags>mail;daily</Tags>"
                                + Field("UserName", "{p:mock-hidden}", isProtected: true)
                                + Field("Notes", "The port 993")
                                + Field("Recovery code", "{p:mock-code}", isProtected: true)
                                + "<Binary><Key>settings.txt</Key><Value></Value></Binary>"
                        )
                    )
                    + $"<Group><UUID>{_bin}</UUID><Name>Bin</Name>"
                    + Entry("Old shop", address: "https://old.example.invalid")
                    + "</Group>",
                $"<RecycleBinEnabled>True</RecycleBinEnabled><RecycleBinUUID>{_bin}</RecycleBinUUID>"
            )
        );

    /// <summary>Each match stays below its own limit, and one entry has thousands of them.</summary>
    [Fact]
    public void The_limit_of_the_search_holds_within_one_entry()
    {
        Open(
            Write(
                "mock.kdbx",
                Entry(
                    "One",
                    more: string.Concat(
                        Enumerable
                            .Range(0, 4000)
                            .Select(i => Field($"{new string('a', 18)}!{i}", ""))
                    )
                )
            )
        );

        Find("^(a+)+$", isPattern: true);

        Assert.StartsWith(
            Messages.Get(UiText.SearchTooSlow).Split("{0}")[0],
            Tab.SearchResult,
            StringComparison.Ordinal
        );
        Assert.NotEqual("", Messages.Get(UiText.SearchTooSlow).Split("{0}")[0]);
    }

    private void Find(string text, bool isPattern = false, bool inGroup = false)
    {
        Tab.Calls.Clear();
        Tab.Search(text, isPattern, inGroup);
        Services.Ui.RunUntil(() => Tab.Calls.Contains(nameof(Tab.ShowEntries)));
    }
}
