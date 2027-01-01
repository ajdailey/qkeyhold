using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using QKeyhold.Ui.Databases;

namespace QKeyhold.Ui.Tests.Databases;

public sealed class NotesViewTests
{
    /// <summary>What the view adds and what shows nothing.</summary>
    private static readonly char[] _directions = ['\u200f', '\u061c'];

    [Theory]
    [InlineData("", 1)]
    [InlineData("short\nnotes", 1)]
    public void Short_notes_are_one_part(string text, int parts) =>
        Assert.Equal(parts, NotesView.Split(text).Count());

    [Fact]
    public void Parts_of_long_notes_make_the_whole_text()
    {
        var words = string.Concat(Enumerable.Range(0, 3000).Select(i => $"w{i} "));
        Assert.Equal(words, string.Join(' ', Parts(words)));
        var lines = words.Replace(' ', '\n');
        Assert.Equal(lines, string.Join('\n', Parts(lines)));
        // Without a place to split, no character is cut in two.
        var faces = "x" + string.Concat(Enumerable.Repeat("\U0001F600", 3000));
        Assert.Equal(faces, string.Concat(Parts(faces)));
        Assert.All(Parts(faces), part => Assert.False(char.IsLowSurrogate(part[0])));
        // Nor is a mark taken from its letter.
        var marks = string.Concat(Enumerable.Repeat("e\u0301\u0323", 3000));
        Assert.Equal(marks, string.Concat(Parts(marks)));
        Assert.All(Parts(marks), part => Assert.Equal('e', part[0]));
        // A letter with more marks than a part can have is cut all the same.
        var tower = "e" + new string('\u0301', 5000);
        Assert.Equal(tower, string.Concat(Parts(tower)));

        static string[] Parts(string text) =>
            [.. NotesView.Split(text).Select(part => text.Substring(part.Start, part.Length))];
    }

    /// <summary>How many fonts a part needs is known only when it is laid out.</summary>
    [AvaloniaTheory]
    [InlineData("list")]
    [InlineData("numbers")]
    [InlineData("arabic")]
    [InlineData("mixed")]
    [InlineData("emoji")]
    [InlineData("rare")]
    [InlineData("missing")]
    [InlineData("flip")]
    [InlineData("marks")]
    public void Nothing_of_a_text_is_left_out(string kind)
    {
        var text = Text(kind);
        var view = new NotesView(text);
        var window = new Window
        {
            Width = 500,
            Height = 400,
            Content = new ScrollViewer { Content = view },
        };
        window.Show();
        var scroll = (ScrollViewer)window.Content;

        for (var y = 0.0; y == 0 || y < scroll.Extent.Height; y += 300)
        {
            scroll.Offset = new Vector(0, y);
            Layout();
        }

        var at = 0;
        foreach (var block in view.Children.OfType<TextBlock>())
        {
            Assert.NotNull(block.Text);
            Assert.DoesNotContain(FittedText.More, block.Text, StringComparison.Ordinal);
            at = Follow(text, at, block.Text);
        }
        Assert.Equal(text.Length, at);
        window.Close();

        void Layout()
        {
            window.UpdateLayout();
            while (TextTurn.IsAwaited)
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
        }
    }

    /// <summary>The screen has the order of the whole line, whatever part a number is in.</summary>
    [AvaloniaTheory]
    // Behind a letter from right to left a number stands on its left, and right of what follows.
    [InlineData("\u05d0\u05d1 12 \u05d2\u05d3", 3)]
    [InlineData("\u05d0\u05d1 (12) \u05d2\u05d3", 3)]
    [InlineData("\u0627\u0628 12-34 \u062c\u062f", 3)]
    // A sign at the end belongs to what follows in the next part.
    [InlineData("\u05d0\u05d1: \u05d2\u05d3", 3)]
    [InlineData("\u05d0\u05d1: 12", 3)]
    // From left to right nothing changes, and a line end ends it.
    [InlineData("ab: 12 \u05d2\u05d3", 3)]
    [InlineData("\u05d0\u05d1: cd", 3)]
    [InlineData("\u05d0\u05d1\n12 \u05d2\u05d3", 2)]
    public void A_cut_keeps_the_order_of_a_line(string text, int end)
    {
        var whole = Places(text, 0, text.Length, text);
        foreach (var (start, length) in new[] { (0, end), (end + 1, text.Length - end - 1) })
        {
            var part = text.Substring(start, length);

            var kept = CutDirection.Keep(text, start, length, part);

            var places = Places(text, start, length, kept);
            Assert.Equal(Width(part), Width(kept), 0.01);
            Assert.Equal(
                Enumerable.Range(0, length).OrderBy(i => whole[start + i]),
                Enumerable.Range(0, length).OrderBy(i => places[i])
            );
        }

        static double Width(string shown)
        {
            var block = new TextBlock { Text = shown };
            block.Measure(Size.Infinity);
            return block.TextLayout.WidthIncludingTrailingWhitespace;
        }

        // Where each character is from the left.
        static double[] Places(string text, int start, int length, string shown)
        {
            var block = new TextBlock { Text = shown };
            block.Measure(Size.Infinity);
            var added = shown.Length > 0 && _directions.Contains(shown[0]) ? 1 : 0;
            return
            [
                .. Enumerable
                    .Range(0, length)
                    .Select(i =>
                    {
                        var place = block.TextLayout.HitTestTextRange(added + i, 1).Single();
                        // The lines of the whole text one behind the other.
                        return place.Center.X + (place.Y * 1000);
                    }),
            ];
        }
    }

    /// <summary>Goes along the text with a part of it, and returns where the part ends.</summary>
    private static int Follow(string text, int at, string part)
    {
        var shown = part.Trim(_directions);
        if (at > 0 && at < text.Length && text[at] is '\n' or ' ' && !shown.StartsWith(text[at]))
        {
            at++;
        }
        foreach (var rune in shown.EnumerateRunes())
        {
            Assert.True(at < text.Length, "More than the text");
            var expected = Rune.GetRuneAt(text, at);
            // The sign for a character that no font has.
            Assert.True(rune == expected || rune.Value == 0x25A1, $"{expected} at {at}: {rune}");
            at += expected.Utf16SequenceLength;
        }
        // The line end or blank behind the last part.
        return at == text.Length - 1 && text[at] is '\n' or ' ' ? at + 1 : at;
    }

    private static string Text(string kind)
    {
        var text = new StringBuilder();
        for (var i = 0; i < 400; i++)
        {
            text.Append(
                kind switch
                {
                    "list" => $"\u2705 a{i}\n",
                    "numbers" => $"\u05d0\u05d1 {i}, (\u05d2) ",
                    "arabic" => $"\u0627\u0628 {i}-{i}: ",
                    "mixed" =>
                        $"\u10d0{i}\u0e01\u4e2d \u0431\u1210\u13a0{(i % 40 == 0 ? "\n" : "")}",
                    "emoji" => $"a{new Rune(0x1F600 + (i % 70))}\u2764\ufe0f",
                    "rare" => new Rune(0x20000 + (i * 7)).ToString(),
                    "missing" => $"{new Rune(0x1E030 + (i % 60))}{new Rune(0x12480 + (i % 180))}",
                    "flip" => $"{new Rune(0x20000 + (i * 37))}{(char)(0x4e00 + (i * 7))}",
                    _ => "e\u0336\u030d\u030e\u0304",
                }
            );
        }
        return text.ToString();
    }
}
