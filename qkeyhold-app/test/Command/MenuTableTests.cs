using QKeyhold.App.Command;
using QKeyhold.App.I18n;

namespace QKeyhold.App.Tests.Command;

public sealed class MenuTableTests
{
    [Fact]
    public void The_window_menu_bar_holds_every_command_once() =>
        Assert.Equal(
            Enum.GetValues<CommandId>().Order(),
            Commands(MenuTable.Menus(applicationMenu: false)).Order()
        );

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void No_line_of_a_menu_stands_alone(bool applicationMenu) =>
        Assert.All(MenuTable.Menus(applicationMenu), menu =>
        {
            Assert.IsNotType<MenuSeparator>(menu.Entries[0]);
            Assert.IsNotType<MenuSeparator>(menu.Entries[^1]);
            Assert.DoesNotContain(menu.Entries.Zip(menu.Entries.Skip(1)), pair =>
                pair is (MenuSeparator, MenuSeparator)
            );
        });

    [Fact]
    public void An_application_menu_takes_About_Preferences_and_Exit_and_leaves_no_gap()
    {
        var menus = MenuTable.Menus(applicationMenu: true);

        Assert.Equal(
            Enum.GetValues<CommandId>()
                .Except([CommandId.About, CommandId.Preferences, CommandId.Exit])
                .Order(),
            Commands(menus).Order()
        );
        Assert.All(menus, menu => Assert.IsNotType<MenuSeparator>(menu.Entries[^1]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Every_menu_and_item_has_an_access_key_of_its_own(bool applicationMenu) =>
        CheckKeys(MenuTable.Menus(applicationMenu));

    /// <summary>They show together with the menu bar, the status bar and the recent files.</summary>
    [Fact]
    public void The_form_to_unlock_has_access_keys_of_its_own()
    {
        UiText[] labels =
        [
            UiText.UnlockPassword,
            UiText.ButtonChooseKeyFile,
            UiText.ButtonRemoveKeyFile,
            UiText.ButtonUnlock,
            UiText.CommandOpen,
            UiText.StatusWarnings,
            .. MenuTable.Menus(applicationMenu: false).Select(menu => menu.Text),
        ];
        var keys = labels.Select(label => Mnemonics.Key(Messages.Get(label))).ToList();

        Assert.DoesNotContain(null, keys);
        Assert.Equal(keys.Distinct(), keys);
    }

    private static void CheckKeys(IReadOnlyList<MenuEntry> entries)
    {
        var labels = entries
            .Select(entry =>
                entry switch
                {
                    MenuCommand command => Messages.Get(command.Text),
                    MenuGroup group => Messages.Get(group.Text),
                    _ => null,
                }
            )
            .OfType<string>()
            .ToList();
        var keys = labels.Select(Mnemonics.Key).ToList();
        Assert.True(!keys.Contains(null), "No access key: " + string.Join(", ", labels));
        Assert.True(
            keys.Distinct().Count() == keys.Count,
            "Same key: " + string.Join(", ", labels)
        );
        foreach (var group in entries.OfType<MenuGroup>())
        {
            CheckKeys(group.Entries);
        }
    }

    private static IEnumerable<CommandId> Commands(IEnumerable<MenuEntry> entries) =>
        entries.SelectMany(entry =>
            entry switch
            {
                MenuCommand command => [command.Command],
                MenuGroup group => Commands(group.Entries),
                _ => [],
            }
        );
}
