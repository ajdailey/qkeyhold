using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using QKeyhold.Ui.Secrets;

namespace QKeyhold.Ui.Tests.Secrets;

/// <summary>
/// Texts of a hostile file that hold up the UI when they show: one character can have thousands of
/// parts.
/// </summary>
public sealed class SecretCostTests : IDisposable
{
    private readonly SecretBuffers _buffers = new();

    public void Dispose() => _buffers.Dispose();

    [AvaloniaTheory]
    [InlineData("\u200C")]
    [InlineData("\u0301")]
    [InlineData("\U000E0067")]
    public void A_character_shows_a_limited_number_of_its_parts(string part)
    {
        var glyphs = new SecretGlyphs(Typeface.Default, 14);
        var (most, longer) = (Character(part, 100), Character(part, 60_000));

        Assert.Equal(Width(most), Width(longer));

        Assert.InRange(_buffers.Largest, 1, 128);

        double Width(string text) => glyphs.Width(text, 0, text.Length);
    }

    /// <summary>The longest emoji have 10 parts, and a letter has at most 30 marks in real text.</summary>
    [AvaloniaFact]
    public void Up_to_32_parts_show_whole()
    {
        var glyphs = new SecretGlyphs(Typeface.Default, 14);
        var (letter, box) = (glyphs.Width("a", 0, 1), glyphs.Width("\u200C", 0, 1));
        var rest = glyphs.Width("\u2026", 0, 1);

        Assert.Equal(letter + (31 * box), Width(31), 1e-6);
        Assert.Equal(letter + (31 * box) + rest, Width(32), 1e-6);

        double Width(int parts) => glyphs.Width(Character("\u200C", parts), 0, 1 + parts);
    }

    /// <summary>The parts behind the right edge are not drawn, with any font.</summary>
    [AvaloniaFact]
    public void Drawing_stops_at_the_right_edge()
    {
        var glyphs = new SecretGlyphs(Typeface.Default, 14);
        var text = Character("\u200C", 30);
        var box = glyphs.Width("\u200C", 0, 1);

        Assert.True(IsInkBehind(double.PositiveInfinity));
        Assert.False(IsInkBehind(40));

        bool IsInkBehind(double right)
        {
            var size = new PixelSize(600, 40);
            using var picture = new RenderTargetBitmap(size);
            using (var context = picture.CreateDrawingContext())
            {
                var at = new Point(0, glyphs.Baseline);
                glyphs.Draw(context, Brushes.Black, text, 0, text.Length, at, right);
            }
            var pixels = new int[size.Width * size.Height];
            var held = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                picture.CopyPixels(
                    new PixelRect(size),
                    held.AddrOfPinnedObject(),
                    pixels.Length * sizeof(int),
                    size.Width * sizeof(int)
                );
            }
            finally
            {
                held.Free();
            }
            // The last box starts before the edge.
            var first = (int)Math.Ceiling(40 + box) + 1;
            return pixels.Where((_, index) => index % size.Width >= first).Any(pixel => pixel != 0);
        }
    }

    /// <summary>
    /// On a quiet host each draw takes less than 50 ms; the times are in the output. The bound in
    /// the test only finds a cost that grows with the square of the length, on any host.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("a\u200C", 1)]
    [InlineData("a\u0301", 1)]
    [InlineData("a\U000E0067", 1)]
    [InlineData("a\U000E0067", 2)]
    [InlineData("\u1100", 0)]
    public void A_long_hostile_text_shows_at_once(string text, int repeated)
    {
        using var fixture = new SecretFieldFixture();
        fixture.Field.IsShown = true;
        Draw();
        var rest = repeated == 1 ? text[1..] : text;
        var count = (SecretEditor.LargestLoaded / rest.Length) + 1;
        var stored = (repeated == 1 ? "a" : "") + string.Concat(Enumerable.Repeat(rest, count));
        stored = stored[..SecretEditor.LargestLoaded];

        List<(string Step, double Milliseconds)> steps =
        [
            ("load", Time(() => Assert.True(fixture.Field.Load(stored)))),
            ("draw hidden", Time(Draw)),
            ("look", Time(() => _ = fixture.Field.HasInvisible)),
            ("show", Time(() => fixture.Field.IsShown = true)),
            ("draw", Time(Draw)),
            ("key", Time(() => fixture.Press(Avalonia.Input.PhysicalKey.ArrowLeft))),
            ("draw", Time(Draw)),
        ];

        TestContext.Current.TestOutputHelper!.WriteLine(
            string.Join(", ", steps.Select(step => $"{step.Step} {step.Milliseconds:F1} ms"))
        );
        Assert.All(steps, step => Assert.InRange(step.Milliseconds, 0, 10_000));

        void Draw()
        {
            using var frame = fixture.Window.CaptureRenderedFrame();
        }
    }

    private static double Time(Action action)
    {
        var watch = Stopwatch.StartNew();
        action();
        return watch.Elapsed.TotalMilliseconds;
    }

    private static string Character(string part, int parts) =>
        "a" + string.Concat(Enumerable.Repeat(part, parts));
}
