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
        Assert.Equal("Cmd+Shift+Q", new KeyStroke(StrokeKey.Q, Shift: true).Text(mac: true));
    }

    /// <summary>Its menus show Page Down and Page Up like the arrow keys. Both keys work.</summary>
    [Fact]
    public void On_macOS_the_menu_shows_Tab_for_the_tabs()
    {
        var keymap = Keymap.Defaults(mac: true);

        Assert.Equal("Ctrl+Tab", keymap.MenuText(CommandId.NextTab));
        Assert.Equal("Ctrl+Shift+Tab", keymap.MenuText(CommandId.PreviousTab));
        Assert.Equal(CommandId.NextTab, keymap.Find(new KeyStroke(StrokeKey.PageDown)));
        Assert.Equal(CommandId.PreviousTab, keymap.Find(new KeyStroke(StrokeKey.PageUp)));
    }

    /// <summary>The system has Quit in the application menu, with its key.</summary>
    [Fact]
    public void On_macOS_Exit_has_no_stroke_of_ours() =>
        Assert.Equal("", Keymap.Defaults(mac: true).MenuText(CommandId.Exit));

    /// <summary>The keys of KeePass, and on macOS those of MacPass beside them, behind in the table.</summary>
    [Fact]
    public void Copies_have_the_keys_of_KeePass_and_on_macOS_those_of_MacPass_too()
    {
        var (mac, other) = (Keymap.Defaults(mac: true), Keymap.Defaults(mac: false));
        foreach (var keymap in new[] { mac, other })
        {
            Assert.Equal(CommandId.CopyPassword, keymap.Find(new KeyStroke(StrokeKey.C)));
            Assert.Equal(CommandId.CopyUserName, keymap.Find(new KeyStroke(StrokeKey.B)));
            Assert.Equal(
                CommandId.CopyAddress,
                keymap.Find(new KeyStroke(StrokeKey.U, Shift: true))
            );
            Assert.Equal(CommandId.Search, keymap.Find(new KeyStroke(StrokeKey.F)));
        }
        var (shift, option) = (
            new KeyStroke(StrokeKey.C, Shift: true),
            new KeyStroke(StrokeKey.C, Option: true)
        );
        Assert.Equal(CommandId.CopyUserName, mac.Find(shift));
        Assert.Equal(CommandId.CopyPassword, mac.Find(option));
        Assert.Null(other.Find(shift));
        Assert.Null(other.Find(option));
        Assert.Equal("Cmd+C", mac.MenuText(CommandId.CopyPassword));
        Assert.Equal("Cmd+B", mac.MenuText(CommandId.CopyUserName));
        Assert.Equal("Cmd+,", mac.MenuText(CommandId.Preferences));
    }

    [Fact]
    public void Ctrl_goes_with_Tab_on_macOS_too()
    {
        Assert.Equal("Ctrl+Tab", new KeyStroke(StrokeKey.Tab).Text(mac: true));
        Assert.Equal(
            CommandId.PreviousTab,
            Keymap.Defaults(mac: true).Find(new KeyStroke(StrokeKey.Tab, Shift: true))
        );
    }

    [Fact]
    public void Shift_makes_it_another_stroke()
    {
        var keymap = Keymap.Defaults(mac: false);

        Assert.Equal(CommandId.Exit, keymap.Find(new KeyStroke(StrokeKey.Q)));
        Assert.Null(keymap.Find(new KeyStroke(StrokeKey.Q, Shift: true)));
    }
}
