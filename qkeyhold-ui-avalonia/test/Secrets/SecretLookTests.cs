using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace QKeyhold.Ui.Tests.Secrets;

/// <summary>A secret field beside the toolkit's text box, and what its picture gives away.</summary>
public sealed class SecretLookTests : IDisposable
{
    private readonly SecretFieldFixture _fixture = new();
    private readonly TextBox _box = new();

    public SecretLookTests()
    {
        _fixture.Panel.Children.Add(_box);
        _fixture.Window.UpdateLayout();
    }

    public void Dispose() => _fixture.Dispose();

    [AvaloniaTheory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void It_looks_like_a_text_box(string theme)
    {
        Application.Current!.RequestedThemeVariant =
            theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        var plain = Compare();

        _box.Focus();
        var focusedBox = Look(_box, "PART_BorderElement");
        _fixture.Field.Focus();
        Assert.Equal(focusedBox, Look(_fixture.Field, "Frame"));
        Assert.NotEqual(plain, focusedBox);

        _fixture.Other.Focus();
        (_box.IsEnabled, _fixture.Field.IsEnabled) = (false, false);
        Assert.NotEqual(plain, Compare());

        (_box.IsEnabled, _fixture.Field.IsEnabled) = (true, true);
        DataValidationErrors.SetErrors(_box, ["Mock"]);
        _fixture.Field.HasError = true;
        Assert.NotEqual(plain, Compare());

        string Compare()
        {
            _fixture.Other.Focus();
            var expected = Look(_box, "PART_BorderElement");
            Assert.Equal(expected, Look(_fixture.Field, "Frame"));
            return expected;
        }
    }

    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(2)]
    public void Text_size_and_scale_change_it_like_a_text_box(double scaling)
    {
        _fixture.Window.SetRenderScaling(scaling);
        foreach (var size in new[] { 14.0, 28.0 })
        {
            TextElement.SetFontSize(_fixture.Panel, size);
            _box.FontSize = size;
            _fixture.Field.FontSize = size;
            _fixture.Window.UpdateLayout();
            Assert.Equal(_box.Bounds.Height, _fixture.Field.Bounds.Height, 1.0);
        }
    }

    [AvaloniaFact]
    public void A_hidden_picture_shows_only_the_number_of_characters()
    {
        var three = Picture("abc");

        Assert.Equal(three, Picture("W\U0001F511\u6587"));
        Assert.NotEqual(three, Picture("abcd"));
        Assert.NotEqual(three, Picture(""));
    }

    [AvaloniaTheory]
    [InlineData("a", "b")]
    [InlineData("e", "e\u0301")]
    [InlineData("\u6587", "\u5B57")]
    [InlineData("", " \u200B")]
    [InlineData("", "\u0007")]
    public void Shown_characters_are_told_apart(string one, string other)
    {
        Assert.SkipUnless(HasFont(one) && HasFont(other), "The system has no font for it");
        _fixture.Field.IsShown = true;

        Assert.NotEqual(Picture(one), Picture(other));
    }

    [AvaloniaTheory]
    [InlineData("mockpass", "mock\u200Cpass")]
    [InlineData("mockpass", "mockpass\u200D")]
    [InlineData("mockpass", "mockpass\uFE0F")]
    [InlineData("mockpass", "mockpass\U000E0041")]
    [InlineData("mockpass", "mockpass\u3164")]
    [InlineData("mockpass", "mockpass\u00A0")]
    [InlineData("mockpass", "mock\npass")]
    [InlineData("mock\npass", "mock\r\npass")]
    public void A_character_the_user_cannot_see_shows(string text, string other)
    {
        _fixture.Field.IsShown = true;

        Assert.NotEqual(Picture(text), Picture(other));
    }

    /// <summary>A key in a long text would take too long otherwise.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_key_measures_only_its_neighbors(bool shown)
    {
        var text = new string('k', 4000);
        Assert.True(_fixture.Field.Load(text));
        _fixture.Field.IsShown = shown;
        Assert.Equal(text.Length, _fixture.Line.Measured);

        _fixture.Type("x");

        Assert.InRange(_fixture.Line.Measured, 1, 10);
    }

    /// <summary>A control character is drawn as another one, so it needs no font.</summary>
    private static bool HasFont(string text) =>
        text.EnumerateRunes()
            .All(rune =>
                Rune.IsControl(rune)
                || FontManager.Current.TryMatchCharacter(
                    rune.Value,
                    FontStyle.Normal,
                    FontWeight.Normal,
                    FontStretch.Normal,
                    null,
                    null,
                    out _
                )
            );

    private byte[] Picture(string text)
    {
        // Without the focus, as the caret is part of the picture.
        _fixture.Other.Focus();
        var shown = _fixture.Field.IsShown;
        Assert.True(_fixture.Field.Load(text));
        _fixture.Field.IsShown = shown;
        _fixture.Window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
        using var frame = _fixture.Window.CaptureRenderedFrame()!;
        var at = _fixture.Line.TranslatePoint(default, _fixture.Window)!.Value;
        var size = _fixture.Line.Bounds.Size;
        return Pixels(
            frame,
            new PixelRect((int)at.X, (int)at.Y, (int)size.Width, (int)size.Height)
        );
    }

    private static byte[] Pixels(WriteableBitmap frame, PixelRect part)
    {
        using var locked = frame.Lock();
        var pixels = new byte[part.Width * part.Height * 4];
        for (var row = 0; row < part.Height; row++)
        {
            Marshal.Copy(
                locked.Address + ((part.Y + row) * locked.RowBytes) + (part.X * 4),
                pixels,
                row * part.Width * 4,
                part.Width * 4
            );
        }
        return pixels;
    }

    private string Look(Control field, string frame)
    {
        _fixture.Window.UpdateLayout();
        var border = field
            .GetVisualDescendants()
            .OfType<Border>()
            .First(each => each.Name == frame);
        return string.Join(
            '|',
            Color(border.Background),
            Color(border.BorderBrush),
            border.BorderThickness,
            border.CornerRadius,
            Color(field.GetValue(TextElement.ForegroundProperty)),
            border.Bounds.Size
        );
    }

    private static string? Color(IBrush? brush) =>
        brush is ISolidColorBrush solid ? $"{solid.Color} {solid.Opacity}" : brush?.ToString();
}
