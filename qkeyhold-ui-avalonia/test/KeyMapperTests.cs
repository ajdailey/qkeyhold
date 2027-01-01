using Avalonia.Input;
using QKeyhold.App.Command;

namespace QKeyhold.Ui.Tests;

public sealed class KeyMapperTests
{
    [Theory]
    [InlineData(false, KeyModifiers.Control, true)]
    [InlineData(false, KeyModifiers.Meta, false)]
    [InlineData(false, KeyModifiers.None, false)]
    [InlineData(false, KeyModifiers.Control | KeyModifiers.Alt, false)]
    [InlineData(true, KeyModifiers.Meta, true)]
    [InlineData(true, KeyModifiers.Control, false)]
    public void A_shortcut_has_the_modifier_of_the_platform(
        bool mac,
        KeyModifiers held,
        bool expected
    ) =>
        Assert.Equal(
            expected ? new KeyStroke(StrokeKey.Q) : null,
            Stroke(mac, Key.Q, "q", PhysicalKey.Q, held)
        );

    [Fact]
    public void Shift_is_part_of_the_stroke() =>
        Assert.Equal(
            new KeyStroke(StrokeKey.Q, Shift: true),
            Stroke(false, Key.Q, "Q", PhysicalKey.Q, KeyModifiers.Control | KeyModifiers.Shift)
        );

    /// <summary>Option with a letter types a sign on macOS. Elsewhere Ctrl and Alt are AltGr.</summary>
    [Theory]
    [InlineData(true, KeyModifiers.Meta | KeyModifiers.Alt, true)]
    [InlineData(true, KeyModifiers.Control | KeyModifiers.Alt, false)]
    [InlineData(true, KeyModifiers.Alt, false)]
    [InlineData(false, KeyModifiers.Control | KeyModifiers.Alt, false)]
    [InlineData(false, KeyModifiers.Control | KeyModifiers.Meta, false)]
    public void Option_is_part_of_the_stroke_on_macOS(bool mac, KeyModifiers held, bool expected) =>
        Assert.Equal(
            expected ? new KeyStroke(StrokeKey.C, Option: true) : null,
            Stroke(mac, Key.C, "\u00e7", PhysicalKey.C, held)
        );

    [Theory]
    [InlineData(true, KeyModifiers.Control, true)]
    [InlineData(false, KeyModifiers.Control, true)]
    [InlineData(true, KeyModifiers.Meta, false)]
    [InlineData(false, KeyModifiers.None, false)]
    [InlineData(false, KeyModifiers.Alt, false)]
    public void Tab_goes_with_Ctrl_on_every_system(bool mac, KeyModifiers held, bool expected)
    {
        Assert.Equal(
            expected ? new KeyStroke(StrokeKey.Tab) : null,
            Stroke(mac, Key.Tab, "\t", PhysicalKey.Tab, held)
        );
        Assert.Equal(
            expected ? new KeyStroke(StrokeKey.Tab, Shift: true) : null,
            Stroke(mac, Key.Tab, "\t", PhysicalKey.Tab, held | KeyModifiers.Shift)
        );
    }

    /// <summary>A French layout has A in that place, a Russian one a letter of its script.</summary>
    [Fact]
    public void The_place_of_a_key_counts_only_on_a_layout_of_another_script()
    {
        Assert.Null(Stroke(false, Key.A, "a", PhysicalKey.Q, KeyModifiers.Control));
        Assert.Equal(
            new KeyStroke(StrokeKey.Q),
            Stroke(false, Key.None, "\u0439", PhysicalKey.Q, KeyModifiers.Control)
        );
    }

    private static KeyStroke? Stroke(
        bool mac,
        Key key,
        string symbol,
        PhysicalKey place,
        KeyModifiers held
    ) =>
        new KeyMapper(mac).Stroke(
            new KeyEventArgs
            {
                Key = key,
                KeySymbol = symbol,
                PhysicalKey = place,
                KeyModifiers = held,
            }
        );
}
