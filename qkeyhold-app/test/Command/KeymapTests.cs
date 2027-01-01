using QKeyhold.App.Command;

namespace QKeyhold.App.Tests.Command;

public sealed class KeymapTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void No_stroke_is_bound_twice(bool mac)
    {
        var strokes = Keymap.Defaults(mac).Bindings.Select(binding => binding.Stroke).ToList();

        Assert.Equal(strokes.Distinct(), strokes);
    }

    [Fact]
    public void A_menu_shows_the_stroke_in_the_words_of_the_platform()
    {
        Assert.Equal("Ctrl+Q", Keymap.Defaults(mac: false).MenuText(CommandId.Exit));
        Assert.Equal("", Keymap.Defaults(mac: false).MenuText(CommandId.About));
        Assert.Equal("Ctrl+PgDn", Keymap.Defaults(mac: false).MenuText(CommandId.NextTab));
        Assert.Equal("Cmd+PgUp", Keymap.Defaults(mac: true).MenuText(CommandId.PreviousTab));
        Assert.Equal("Cmd+Shift+Q", new KeyStroke(StrokeKey.Q, Shift: true).Text(mac: true));
    }

    /// <summary>The system has Quit in the application menu, with its key.</summary>
    [Fact]
    public void On_macOS_Exit_has_no_stroke_of_ours() =>
        Assert.Equal("", Keymap.Defaults(mac: true).MenuText(CommandId.Exit));

    [Fact]
    public void Shift_makes_it_another_stroke()
    {
        var keymap = Keymap.Defaults(mac: false);

        Assert.Equal(CommandId.Exit, keymap.Find(new KeyStroke(StrokeKey.Q)));
        Assert.Null(keymap.Find(new KeyStroke(StrokeKey.Q, Shift: true)));
    }
}
