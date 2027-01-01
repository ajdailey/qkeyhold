using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using QKeyhold.App.View;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Ui.Tests.Databases;

/// <summary>Searches the memory of a process with the real window for what a lock has to take away.</summary>
public sealed class WindowMemoryTests(ITestOutputHelper output)
{
    private const int _entries = 400;

    [Fact]
    public async Task Of_what_no_row_has_shown_nothing_stays_after_a_lock()
    {
        Assert.SkipUnless(
            OperatingSystem.IsLinux(),
            "Only Linux shows a program the memory of its child."
        );
        using var folder = new TemporaryFolder();
        // A number without a secret in front, so that the child can tell which ones it has shown.
        string[][] texts =
        [
            .. Enumerable
                .Range(0, _entries)
                .Select(i => new[] { $"{i:D4}-{Random()}", Random(), Random(), Random() }),
        ];
        File.WriteAllBytes(
            folder.File("mock.kdbx"),
            MockFile
                .Version4(
                    MockFile.Wrap(
                        string.Concat(
                            texts.Select(each =>
                                MockContent.Entry(
                                    each[0],
                                    each[1],
                                    $"https://{each[2]}/",
                                    more: MockContent.Field("Notes", each[3])
                                )
                            )
                        )
                    ),
                    isCompressed: true
                )
                .Build()
        );
        HashSet<int> shown = [];

        var found = await SearchedChild.SearchAsync(
            typeof(WindowMemoryTests),
            nameof(ShowAndLock),
            folder,
            () =>
            {
                shown =
                [
                    .. File.ReadAllLines(folder.File("shown"))
                        .Select(line => int.Parse(line, CultureInfo.InvariantCulture)),
                ];
                return texts
                    .SelectMany((each, i) => each.Select((text, part) => (Text: text, i, part)))
                    .SelectMany(each =>
                        new[]
                        {
                            ($"{each.i} {each.part}", Encoding.UTF8.GetBytes(each.Text)),
                            ($"{each.i} {each.part} UTF-16", Encoding.Unicode.GetBytes(each.Text)),
                        }
                    )
                    .ToDictionary(needle => needle.Item1, needle => needle.Item2);
            }
        );

        var (ofShown, others) = (
            found.Keys.Where(IsShown).ToList(),
            found.Keys.Where(key => !IsShown(key)).ToList()
        );
        output.WriteLine($"{shown.Count} entries shown; {ofShown.Count} of their texts found");
        Assert.InRange(shown.Count, 20, _entries / 2);
        Assert.Empty(others);

        bool IsShown(string key) =>
            shown.Contains(int.Parse(key.Split(' ')[0], CultureInfo.InvariantCulture));
    }

    [AvaloniaFact(Explicit = true)]
    public async Task ShowAndLock()
    {
        var shown = new HashSet<int>();
        using (var fixture = new DatabaseFixture())
        {
            await fixture.Choose(Path.Combine(SearchedChild.Folder, "mock.kdbx"));
            await fixture.Unlock();
            Note();
            for (var i = 0; i < 3; i++)
            {
                fixture.Press(PhysicalKey.ArrowDown);
                await Wait.Until(() => fixture.AllText().Contains("Notes"));
            }
            fixture.Press(PhysicalKey.PageDown);
            Note();
            var first = fixture.Spoken(fixture.Entries).Min();
            fixture.Click(
                fixture.Tab.Panes.Entries.Header.Children.OfType<Button>().ElementAt(1),
                12,
                12
            );
            await Wait.Until(() => fixture.Spoken(fixture.Entries).Min() != first);
            Note();
            fixture.Press(PhysicalKey.L, RawInputModifiers.Control);
            Assert.Equal(TabState.Locked, fixture.Tab.Header.State);
            await fixture.Cleared();
            fixture.Layout();
            File.WriteAllLines(
                Path.Combine(SearchedChild.Folder, "shown"),
                shown.Select(each => each.ToString(CultureInfo.InvariantCulture))
            );
            await SearchedChild.RunAsync(() => { });

            void Note()
            {
                fixture.Layout();
                shown.UnionWith(
                    fixture.Entries.Lines.Select(line =>
                        int.Parse(line.Spoken[..4], CultureInfo.InvariantCulture)
                    )
                );
            }
        }
    }

    private static string Random() => Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
}
