using System.Security.Cryptography;
using System.Text;
using QKeyhold.App.Command;
using QKeyhold.App.View;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.App.Tests.Databases;

/// <summary>Searches the memory of another process for what a lock has to take away.</summary>
public sealed class LockMemoryTests : DatabaseTest
{
    private const int _entries = 400;

    /// <summary>The rows on the screen, which become strings.</summary>
    private const int _shown = 40;

    private static readonly string[] _searches = ["no such text", "7"];

    [Fact]
    public async Task Of_what_was_not_on_the_screen_nothing_stays_after_a_lock()
    {
        Assert.SkipUnless(
            OperatingSystem.IsLinux(),
            "Only Linux shows a program the memory of its child."
        );
        using var folder = new TemporaryFolder();
        // The number in front puts the first ones on the screen.
        string[] titles = [.. Enumerable.Range(0, _entries).Select(i => $"{i:D4}-{Random()}")];
        var texts = titles.ToDictionary(
            title => title,
            _ => (UserName: Random(), Address: Random(), Notes: Random(), Password: Random())
        );
        var file = MockFile.Version4(
            MockFile.Wrap(
                string.Concat(
                    titles.Select(title =>
                        Entry(
                            title,
                            texts[title].UserName,
                            $"https://{texts[title].Address}/",
                            Field("Notes", texts[title].Notes)
                                + Field(
                                    "Password",
                                    $"{{p:{texts[title].Password}}}",
                                    isProtected: true
                                )
                        )
                    )
                )
            ),
            isCompressed: true
        );
        File.WriteAllBytes(folder.File("mock.kdbx"), file.Build());

        var found = await SearchedChild.SearchAsync(
            typeof(LockMemoryTests),
            nameof(ShowAndLock),
            folder,
            () =>
                titles
                    .SelectMany(
                        (title, i) =>
                        {
                            var (userName, address, notes, password) = texts[title];
                            // The details of the first entry were on the screen too, but no password ever.
                            string[] hidden =
                                i == 0 ? [password]
                                : i < _shown ? [notes, password]
                                : [title, userName, address, notes, password];
                            return hidden;
                        }
                    )
                    .SelectMany(text =>
                        new[]
                        {
                            (text, Encoding.UTF8.GetBytes(text)),
                            (text + " in UTF-16", Encoding.Unicode.GetBytes(text)),
                        }
                    )
                    .ToDictionary(needle => needle.Item1, needle => needle.Item2)
        );

        Assert.Empty(found);
    }

    [Fact(Explicit = true)]
    public Task ShowAndLock() =>
        SearchedChild.RunAsync(() =>
        {
            Open(Path.Combine(SearchedChild.Folder, "mock.kdbx"));
            for (var i = 0; i < _shown; i++)
            {
                Assert.StartsWith($"{i:D4}-", Tab.Entries![i].Title.Text, StringComparison.Ordinal);
            }
            Tab.SelectEntry(0);
            Services.Ui.RunUntil(() => Tab.Details is not null);
            // A search reads every text, a copy and a show read the password.
            foreach (var text in _searches)
            {
                Tab.Calls.Clear();
                Tab.Search(text, isPattern: text.Length > 1);
                Services.Ui.RunUntil(() => Tab.Calls.Contains(nameof(Tab.ShowEntries)));
            }
            Tab.Search("");
            Tab.SelectEntry(0);
            Services.Ui.RunUntil(() => Tab.Details is not null);
            Window.Choose(CommandId.ShowPassword);
            Services.Ui.RunUntil(() => Tab.Shown is not null);
            Window.Choose(CommandId.CopyPassword);
            Services.Ui.RunUntil(() => Window.Countdown is not null);
            foreach (var column in Enum.GetValues<EntryColumn>())
            {
                Tab.Calls.Clear();
                Tab.Sort(column);
                Services.Ui.RunUntil(() => Tab.Calls.Count > 0);
            }
            Window.Choose(CommandId.Lock);
            Assert.True(SpinWait.SpinUntil(() => Reader.IsCleared, TestSettings.Bound));
        });

    private static string Random() => Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
}
