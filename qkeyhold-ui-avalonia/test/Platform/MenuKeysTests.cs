using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using QKeyhold.App.Command;
using QKeyhold.Kdbx.Tests.Support;
using QKeyhold.Ui.Platform;
using QKeyhold.Ui.Tests.Databases;

namespace QKeyhold.Ui.Tests.Platform;

/// <summary>Where a key goes while a menu is open, however it was opened.</summary>
public sealed class MenuKeysTests : IDisposable
{
    private const int _file = 0;
    private const int _view = 2;
    private const int _help = 3;

    private readonly DatabaseFixture _fixture = new();
    private readonly List<CommandId> _chosen = [];

    public MenuKeysTests() => Window.CommandChosen += _chosen.Add;

    private MainWindow Window => _fixture.Window;

    private Menu Menu => Assert.IsType<Menu>(Window.FindControl<Decorator>("MenuHost")!.Child);

    public void Dispose() => _fixture.Dispose();

    /// <summary>Warnings, a button of the window, has the same letter.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_letter_chooses_the_item_and_not_a_button_of_the_window(bool hasForm)
    {
        if (hasForm)
        {
            await Form();
        }
        Window.ShowWarningMarker(true);
        Click(Top(_view));

        Press(PhysicalKey.R);

        Assert.Equal([CommandId.DetailsRight], _chosen);
        Assert.False(Menu.IsOpen);
    }

    /// <summary>The File menu has no R or U, a disabled item counts as none, and Unlock is a button.</summary>
    [AvaloniaTheory]
    [InlineData(PhysicalKey.R)]
    [InlineData(PhysicalKey.U)]
    [InlineData(PhysicalKey.L)]
    [InlineData(PhysicalKey.Digit1)]
    [InlineData(PhysicalKey.Space)]
    [InlineData(PhysicalKey.Tab)]
    [InlineData(PhysicalKey.F10)]
    [InlineData(PhysicalKey.Delete)]
    public async Task A_key_without_an_item_does_nothing(PhysicalKey key)
    {
        await Form();
        Window.ShowWarningMarker(true);
        Click(Top(_file));

        Press(key);
        Window.KeyTextInput("x");

        Assert.Empty(_chosen);
        Assert.True(Top(_file).IsSubMenuOpen);
        await Marker();
    }

    [AvaloniaFact]
    public async Task A_shortcut_does_not_run_behind_a_menu()
    {
        await _fixture.Open(MockContent.Personal());
        _chosen.Clear();
        Click(Top(_help));

        Window.KeyPressQwerty(PhysicalKey.L, RawInputModifiers.Control);
        Assert.Empty(_chosen);
        Press(PhysicalKey.Escape);
        Press(PhysicalKey.Escape);
        Assert.False(Menu.IsOpen);
        Window.KeyPressQwerty(PhysicalKey.L, RawInputModifiers.Control);

        Assert.Equal([CommandId.Lock], _chosen);
    }

    /// <summary>Only the first press counts, until the key goes up.</summary>
    [AvaloniaTheory]
    [InlineData(PhysicalKey.R)]
    [InlineData(PhysicalKey.Enter)]
    public async Task A_key_that_is_held_after_its_choice_does_nothing_more(PhysicalKey key)
    {
        await Form();
        Click(Top(_view));
        Item(CommandId.DetailsRight).Focus();

        Window.KeyPressQwerty(key, RawInputModifiers.None);
        _fixture.Tab.TakeFocus();
        Window.KeyPressQwerty(key, RawInputModifiers.None);
        Window.KeyReleaseQwerty(key, RawInputModifiers.None);

        Assert.Equal([CommandId.DetailsRight], _chosen);
        // Enter would have sent the form.
        Assert.False(_fixture.Tab.Form.FindControl<Control>("FailureBox")!.IsVisible);
        Assert.Equal(App.View.TabState.Locked, _fixture.Tab.Header.State);
    }

    /// <summary>The key went up in another program, which this one does not see.</summary>
    [AvaloniaFact]
    public async Task A_held_key_counts_as_released_after_a_change_of_the_window()
    {
        await Form();
        Click(Top(_view));
        Item(CommandId.DetailsRight).Focus();
        Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        // What the system tells the window.
        Window.PlatformImpl!.Deactivated!();
        Window.PlatformImpl!.Activated!();
        _fixture.Tab.TakeFocus();

        _fixture.Type(Fixture.Password);
        Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);

        await _fixture.Until(App.View.TabState.Open);
    }

    [AvaloniaTheory]
    [InlineData("mouse")]
    [InlineData("Alt")]
    [InlineData("Alt and letter")]
    public async Task Letters_go_through_the_menus_down_to_an_item(string opened)
    {
        if (opened != "Alt and letter")
        {
            await Form();
        }
        Window.ShowWarningMarker(true);
        switch (opened)
        {
            case "mouse":
                Click(Top(_view));
                break;
            case "Alt":
                Press(PhysicalKey.AltLeft);
                Press(PhysicalKey.V);
                break;
            default:
                Window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
                Window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Alt);
                Window.KeyReleaseQwerty(PhysicalKey.V, RawInputModifiers.Alt);
                Window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
                break;
        }
        Assert.True(Top(_view).IsSubMenuOpen);

        Press(PhysicalKey.T);
        Assert.True(Top(_view).Items.OfType<MenuItem>().Last().IsSubMenuOpen);
        // The outer menu has an R, the inner one none.
        Press(PhysicalKey.R);
        Assert.Empty(_chosen);
        Press(PhysicalKey.D);

        Assert.Equal([CommandId.ThemeDark], _chosen);
        Assert.True(Item(CommandId.ThemeDark).IsChecked);
        Assert.False(Menu.IsOpen);
    }

    /// <summary>The key of the place counts on a layout of another script.</summary>
    [AvaloniaTheory]
    [InlineData("B")]
    [InlineData("\u0438")]
    [InlineData(null)]
    public void Capitals_and_other_scripts_choose_too(string? symbol)
    {
        Click(Top(_view));

        Window.KeyPress(Key.None, RawInputModifiers.None, PhysicalKey.B, symbol);

        Assert.Equal([CommandId.DetailsBelow], _chosen);
    }

    [AvaloniaFact]
    public void With_two_items_of_a_letter_each_press_selects_the_next()
    {
        Item(CommandId.DetailsBelow).Header = "Details on the other _right";
        Click(Top(_view));

        Press(PhysicalKey.R);
        Assert.True(Item(CommandId.DetailsRight).IsSelected);
        Press(PhysicalKey.R);
        Assert.True(Item(CommandId.DetailsBelow).IsSelected);
        Press(PhysicalKey.R);
        Assert.True(Item(CommandId.DetailsRight).IsSelected);

        Assert.Empty(_chosen);
        Press(PhysicalKey.Enter);
        Assert.Equal([CommandId.DetailsRight], _chosen);
    }

    /// <summary>A database that has opened can take the focus while a menu is open.</summary>
    [AvaloniaFact]
    public async Task The_menu_has_the_keys_when_the_form_has_the_focus()
    {
        await Form();
        Click(Top(_file));
        _fixture.Tab.TakeFocus();

        Press(PhysicalKey.U);
        Press(PhysicalKey.ArrowUp);
        Window.KeyTextInput("w");
        Assert.True(Menu.IsOpen);
        Press(PhysicalKey.Escape);
        Assert.False(Menu.IsOpen);

        await Marker();
    }

    /// <summary>Enter without a selected item must not press the default button.</summary>
    [AvaloniaFact]
    public void A_menu_over_a_dialog_keeps_Enter_and_letters()
    {
        var clicks = 0;
        var button = new Button { Content = "_Go", IsDefault = true };
        button.Click += (_, _) => clicks++;
        var target = new Border
        {
            Width = 200,
            Height = 200,
            Child = button,
        };
        var menu = new ContextMenu { Items = { new MenuItem { Header = "_Paste" } } };
        target.ContextMenu = menu;
        var dialog = new Window { Content = target };
        dialog.Show(Window);
        menu.Open(target);

        dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        dialog.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        dialog.KeyPressQwerty(PhysicalKey.G, RawInputModifiers.None);
        dialog.KeyPressQwerty(PhysicalKey.G, RawInputModifiers.Alt);

        Assert.Equal(0, clicks);
        Assert.True(menu.IsOpen);
        menu.Close();
        dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal(1, clicks);
        dialog.Close();
    }

    /// <summary>Shows the form of a database, whose field has the focus.</summary>
    private async Task Form()
    {
        await _fixture.Choose(_fixture.Write("mock.kdbx", MockContent.Personal()));
        Assert.Same(_fixture.Tab.Form.Password.Box, _fixture.Focused);
        _chosen.Clear();
    }

    /// <summary>Only what is typed after the menu closed is in the field.</summary>
    private async Task Marker()
    {
        Menu.Close();
        _fixture.Tab.TakeFocus();
        await _fixture.Unlock();
    }

    private MenuItem Top(int index) => Menu.Items.OfType<MenuItem>().ElementAt(index);

    private CommandMenuItem Item(CommandId command) => _fixture.Main.Item(command);

    private void Click(MenuItem item)
    {
        Window.UpdateLayout();
        var place = item.TranslatePoint(new Point(5, 5), Window)!.Value;
        Window.MouseMove(place);
        Window.MouseDown(place, MouseButton.Left);
        Window.MouseUp(place, MouseButton.Left);
        Assert.True(item.IsSubMenuOpen);
    }

    private void Press(PhysicalKey key)
    {
        Window.KeyPressQwerty(key, RawInputModifiers.None);
        Window.KeyReleaseQwerty(key, RawInputModifiers.None);
    }
}
