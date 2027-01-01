using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using QKeyhold.App.Command;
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

    /// <summary>
    /// A password that was shown, one that was copied, and one that another program pasted: the toolkit makes a
    /// string for each paste, which nothing can clear. That one is told here and no failure.
    /// </summary>
    [Fact]
    public async Task Of_a_password_that_was_shown_or_copied_nothing_stays_after_a_lock()
    {
        Assert.SkipUnless(
            OperatingSystem.IsLinux(),
            "Only Linux shows a program the memory of its child."
        );
        using var folder = new TemporaryFolder();
        string[] names = ["shown", "copied", "pasted"];
        var passwords = names.ToDictionary(name => name, _ => Random());
        File.WriteAllBytes(
            folder.File("mock.kdbx"),
            MockContent.With(
                string.Concat(
                    names.Select(
                        (name, i) =>
                            MockContent.Entry(
                                $"{i} {name}",
                                more: MockContent.Field("Password", passwords[name], true)
                            )
                    )
                )
            )
        );

        var found = await SearchedChild.SearchAsync(
            typeof(WindowMemoryTests),
            nameof(ShowCopyAndLock),
            folder,
            () =>
                passwords
                    .SelectMany(each =>
                        new[]
                        {
                            (each.Key, Encoding.UTF8.GetBytes(each.Value)),
                            (each.Key + " UTF-16", Encoding.Unicode.GetBytes(each.Value)),
                        }
                    )
                    .ToDictionary(needle => needle.Item1, needle => needle.Item2)
        );

        output.WriteLine("Found: " + string.Join(", ", found.Keys));
        Assert.DoesNotContain(found.Keys, key =>
            !key.StartsWith("pasted", StringComparison.Ordinal)
        );
    }

    [AvaloniaFact(Explicit = true)]
    public async Task ShowCopyAndLock()
    {
        using var fixture = new DatabaseFixture();
        await fixture.Choose(Path.Combine(SearchedChild.Folder, "mock.kdbx"));
        await fixture.Unlock();
        var password = new FieldPlace(FieldKind.Password);

        await Select(0);
        fixture.Run(CommandId.ShowPassword);
        await Wait.Until(() =>
            fixture.Tab.Panes.Details.Parts!.Row(password)!.Shown is { Lines: > 0 }
        );
        fixture.Layout();
        fixture.Window.CaptureRenderedFrame()!.Dispose();
        fixture.Run(CommandId.ShowPassword);
        await Select(1);
        await Copy();
        await Select(2);
        await Copy();
        Assert.Equal(24, (await fixture.Clipboard.PasteAsync())!.Length);
        fixture.Press(PhysicalKey.L, RawInputModifiers.Control);
        await fixture.Cleared();
        fixture.Layout();
        await SearchedChild.RunAsync(() => { });

        async Task Select(int row)
        {
            fixture.Entries.Choose(row);
            await Wait.Until(() => fixture.Tab.Panes.Details.Parts is not null);
            fixture.Layout();
        }

        async Task Copy()
        {
            var before = fixture.Clipboard.Data;
            fixture.Press(PhysicalKey.C, RawInputModifiers.Control);
            await Wait.Until(() =>
                fixture.Clipboard.Data is not null && fixture.Clipboard.Data != before
            );
        }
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
                await fixture.Details("Notes");
            }
            fixture.Press(PhysicalKey.PageDown);
            Note();
            var before = fixture.Spoken(fixture.Entries);
            fixture.Click(
                fixture.Tab.Panes.Entries.Header.Children.OfType<Button>().ElementAt(1),
                12,
                12
            );
            // The content is random, so a part of it can be the same.
            await Wait.Until(() => !fixture.Spoken(fixture.Entries).SequenceEqual(before));
            Note();
            // A search reads every text, and shows nothing of it here.
            fixture.Press(PhysicalKey.F, RawInputModifiers.Control);
            fixture.Type("no such text");
            await Wait.Until(() => fixture.Entries.Count == 0);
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
