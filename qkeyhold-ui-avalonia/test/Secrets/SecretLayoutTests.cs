using System.Reflection;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using QKeyhold.Ui.Secrets;

namespace QKeyhold.Ui.Tests.Secrets;

/// <summary>A text measured in parts, as after a key, against the same text measured as a whole.</summary>
public sealed class SecretLayoutTests
{
    private static readonly string[] _pieces =
    [
        "a",
        "mm ",
        "\u0301",
        "\u200D",
        "\u200C",
        "\uFE0F",
        "\U0001F468",
        "\U0001F1E9",
        "\u0628",
        "\u0915\u094D",
        "\r",
        "\n",
        "\uD83D",
        "\uDD11",
        "\u1100",
        "\u1161",
        "0123456789",
    ];

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Measuring_only_what_changed_gives_the_same_places(bool shown)
    {
        var glyphs = new SecretGlyphs(Typeface.Default, 14);
        // Fixed, so that a failure comes again.
#pragma warning disable CA5394 // The numbers only choose the edits.
        var random = new Random(4711);
        var editor = new SecretEditor();
        var layout = new SecretLayout();
        for (var step = 0; step < 3000; step++)
        {
            for (var changes = random.Next(3); changes >= 0; changes--)
            {
                Change(editor, random);
            }
            layout.Measure(editor.Text, glyphs, shown, editor.TakeKept());
            var whole = new SecretLayout();
            whole.Measure(editor.Text, glyphs, shown, default);

            Assert.Equal(whole.Count, layout.Count);
            for (var character = 0; character <= whole.Count; character++)
            {
                Assert.Equal(whole[character].Place, layout[character].Place);
                Assert.Equal(whole[character].Left, layout[character].Left, 1e-6);
            }
        }
#pragma warning restore CA5394
    }

    /// <summary>Characters are measured once, so a key costs the same in a long text.</summary>
    [AvaloniaFact]
    public void A_key_measures_only_the_characters_beside_it()
    {
        var glyphs = new SecretGlyphs(Typeface.Default, 14);
        var editor = new SecretEditor();
        var layout = new SecretLayout();
        editor.Load(new string('m', 4000));
        layout.Measure(editor.Text, glyphs, shown: true, editor.TakeKept());
        editor.Move(2000, select: false);

        editor.Type("x");
        var measured = layout.Measure(editor.Text, glyphs, shown: true, editor.TakeKept());

        Assert.InRange(measured, 1, 4);
    }

    /// <summary>The widths of a shown text tell something about it.</summary>
    [AvaloniaFact]
    public void A_change_and_a_clear_leave_no_places()
    {
        var glyphs = new SecretGlyphs(Typeface.Default, 14);
        var layout = new SecretLayout();
        layout.Measure("mock", glyphs, shown: true, default);
        layout.Measure("mocks", glyphs, shown: true, default);

        Assert.True(IsZero("_spare"));
        Assert.False(IsZero("_stops"));

        layout.Clear();
        Assert.True(IsZero("_stops"));

        bool IsZero(string name)
        {
            var array = (Array)
                typeof(SecretLayout)
                    .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(layout)!;
            Assert.NotEmpty(array);
            var none = Activator.CreateInstance(array.GetType().GetElementType()!);
            return array.Cast<object>().All(each => each.Equals(none));
        }
    }

    [Theory]
    [InlineData("LastResort", true)]
    [InlineData(".LastResort", true)]
    [InlineData("Last Resort High-Efficiency", true)]
    [InlineData("DejaVu Sans", false)]
    [InlineData("", false)]
    public void The_last_resort_of_macOS_is_known_by_its_name(string family, bool isIt) =>
        Assert.Equal(isIt, SecretFonts.IsLastResort(family));

    /// <summary>
    /// A search takes about a millisecond. The test has its own, as some systems have a font with
    /// characters for private use.
    /// </summary>
    [AvaloniaFact]
    public void A_long_text_without_a_font_searches_a_limited_number_of_times()
    {
        var searches = 0;
        var glyphs = new SecretGlyphs(Typeface.Default, 14, _ =>
        {
            searches++;
            return null;
        });
        Assert.Equal(1000, Measure());
        Assert.Equal(SecretFonts.Most, searches);

        Measure();
        Assert.Equal(2 * SecretFonts.Most, searches);

        int Measure() =>
            new SecretLayout().Measure(new string('\uFFFF', 1000), glyphs, shown: true, default);
    }

    private static void Change(SecretEditor editor, Random random)
    {
#pragma warning disable CA5394 // The numbers only choose the edits.
        var place = SecretCharacters.Snap(editor.Text, random.Next(editor.Text.Length + 1));
        switch (random.Next(10))
        {
            case 0:
                editor.Load(string.Concat(random.GetItems(_pieces, random.Next(12))));
                break;
            case 1:
                editor.Clear();
                break;
            case 2 or 3 or 4:
                editor.Delete(place);
                break;
            default:
                editor.Move(place, select: random.Next(4) == 0);
                editor.Type(random.GetItems(_pieces, 1)[0]);
                break;
        }
#pragma warning restore CA5394
    }
}
