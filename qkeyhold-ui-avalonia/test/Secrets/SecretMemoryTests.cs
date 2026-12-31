using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using QKeyhold.Ui.Secrets;

namespace QKeyhold.Ui.Tests.Secrets;

/// <summary>
/// Looks for a mock secret in the memory of the process after it was typed or pasted, and does the
/// same with the toolkit's text box, which shows that the search finds what is there. The counts
/// are in the output.
/// </summary>
public sealed class SecretMemoryTests(ITestOutputHelper output) : IDisposable
{
    private const int _length = 24;

    /// <summary>Looked for: the start alone, as a copy may miss what was typed last.</summary>
    private const int _start = 16;

    /// <summary>The secret, each unit with 0x5A5A mixed in; it exists nowhere else as a whole.</summary>
    private readonly char[] _masked = Create();

    public void Dispose() => CryptographicOperations.ZeroMemory(Bytes(_masked));

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_typed_text_leaves_no_copy(bool shown)
    {
        Assert.SkipUnless(File.Exists("/proc/self/mem"), "Reads the memory as only Linux allows");
        using var fixture = new SecretFieldFixture();
        fixture.Field.IsShown = shown;
        Type(fixture.Window);
        Draw();
        var typed = Search(fixture.Field);

        using (fixture.Field.Take())
        {
            Draw();
        }
        var taken = Search(fixture.Field);

        output.WriteLine($"shown {shown}: text and glyphs {typed}, after Take {taken}");
        Assert.Equal((1, 0, 0), typed);
        Assert.Equal((0, 0, 0), taken);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_text_box_leaves_copies(bool shown)
    {
        Assert.SkipUnless(File.Exists("/proc/self/mem"), "Reads the memory as only Linux allows");
        var box = new TextBox
        {
            PasswordChar = SecretGlyphs.Mark[0],
            RevealPassword = shown,
            IsUndoEnabled = false,
        };
        var window = new Window { Content = box };
        window.Show();
        box.Focus();
        Type(window);
        Draw();
        var typed = Search(box);
        box.Clear();
        Draw();
        var cleared = Search(box);
        window.Close();

        output.WriteLine($"text box, shown {shown}: {typed}, after Clear {cleared}");
        // How much garbage is left depends on the collector; the text itself is there for certain.
        Assert.True(typed.Text > 0);
    }

    [AvaloniaFact]
    public async Task A_pasted_text_stays_only_in_the_string_that_brought_it()
    {
        Assert.SkipUnless(File.Exists("/proc/self/mem"), "Reads the memory as only Linux allows");
        using var fixture = new SecretFieldFixture();
        // Pinned, as the collector would leave a copy where it moved the string from.
        var clipboard = GCHandle.Alloc(Text(), GCHandleType.Pinned);
        try
        {
            await fixture.Field.PasteAsync(() => Task.FromResult((string?)clipboard.Target));
            Draw();
            Assert.Equal((2, 0, 0), Search(fixture.Field));

            fixture.Field.Clear();
            Draw();
            Assert.Equal((1, 0, 0), Search(fixture.Field));
        }
        finally
        {
            clipboard.Free();
        }
    }

    private static char[] Create()
    {
        var masked = GC.AllocateArray<char>(_length, pinned: true);
        for (var index = 0; index < masked.Length; index++)
        {
            masked[index] = (char)(RandomNumberGenerator.GetInt32('a', 'z' + 1) ^ 0x5A5A);
        }
        return masked;
    }

    private static Span<byte> Bytes(char[] text) => MemoryMarshal.AsBytes(text.AsSpan());

    private static void Draw() => AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);

    private void Type(Window window)
    {
        foreach (var letter in _masked)
        {
            window.KeyTextInput(((char)(letter ^ 0x5A5A)).ToString());
            Draw();
        }
    }

    private string Text() => string.Create(_length, _masked, (text, masked) =>
        {
            for (var index = 0; index < text.Length; index++)
            {
                text[index] = (char)(masked[index] ^ 0x5A5A);
            }
        });

    /// <summary>
    /// Counts the copies as UTF-16, as UTF-8 and as glyph numbers of the font, garbage not yet
    /// collected included.
    /// </summary>
    private (int Text, int Utf8, int Glyphs) Search(Visual field)
    {
        var map = Face(field).CharacterToGlyphMap;
        var utf8 = new byte[_start];
        var glyphs = new byte[_start * 2];
        for (var index = 0; index < _start; index++)
        {
            utf8[index] = (byte)_masked[index];
            BitConverter.TryWriteBytes(
                glyphs.AsSpan(index * 2),
                (ushort)(map.GetGlyph(_masked[index] ^ 0x5A5A) ^ 0x5A5A)
            );
        }
        var counts = ProcessMemory.Count(Bytes(_masked)[..(_start * 2)].ToArray(), utf8, glyphs);
        return (counts[0], counts[1], counts[2]);
    }

    private static GlyphTypeface Face(Visual field)
    {
        var typeface = new Typeface(
            Avalonia.Controls.Documents.TextElement.GetFontFamily((Control)field)
        );
        Assert.True(FontManager.Current.TryGetGlyphTypeface(typeface, out var face));
        return face;
    }
}
