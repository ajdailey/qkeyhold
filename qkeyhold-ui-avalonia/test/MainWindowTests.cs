using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.App.Command;
using QKeyhold.App.I18n;
using QKeyhold.App.Log;
using QKeyhold.Core.Util.Os;
using QKeyhold.Ui.Platform;

namespace QKeyhold.Ui.Tests;

public sealed class MainWindowTests : IDisposable
{
    private readonly WindowFixture _fixture = new();

    private MainWindow Window => _fixture.Window;

    public void Dispose() => _fixture.Dispose();

    [AvaloniaFact]
    public void TheWindow_opens_with_its_menus_and_empty_text()
    {
        var menu = Assert.IsType<Menu>(Window.FindControl<Decorator>("MenuHost")!.Child);

        Assert.Equal("QKeyhold", Window.Title);
        Assert.Equal(
            ["_File", "_Entry", "_View", "_Help"],
            menu.Items.Cast<MenuItem>().Select(item => item.Header)
        );
        Assert.Contains(
            Messages.Get(UiText.MainEmpty),
            Window.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text)
        );
    }

    [AvaloniaFact]
    public async Task About_opens_a_dialog_with_details_and_licenses()
    {
        _fixture.Choose(CommandId.About);
        await Wait.Until(() => Window.OwnedWindows.Count == 1);

        var dialog = Assert.IsType<AboutDialog>(Window.OwnedWindows[0]);
        Assert.StartsWith("QKeyhold ", dialog.FindControl<TextBlock>("NameText")!.Text);
        Assert.Contains(
            "Avalonia 12.",
            dialog.FindControl<SelectableTextBlock>("DetailsText")!.Text
        );
        dialog.UpdateLayout();
        AccessKeys.CheckControls(dialog);
        WindowFixture.Click(dialog.FindControl<Button>("LicensesButton")!);

        var licenses = Assert.IsType<TextWindow>(Assert.Single(dialog.OwnedWindows));
        Assert.False(dialog.CanMinimize);
        Assert.False(licenses.CanMinimize);
        licenses.UpdateLayout();
        AccessKeys.CheckControls(licenses);
        Assert.Contains("Apache License", licenses.FindControl<TextBox>("Body")!.Text);
        licenses.Close();
        dialog.Close();
    }

    [AvaloniaFact]
    public void Exit_closes_the_window()
    {
        var closed = false;
        Window.Closed += (_, _) => closed = true;

        _fixture.Choose(CommandId.Exit);

        Assert.True(closed);
    }

    [AvaloniaFact]
    public void A_theme_changes_the_application_and_moves_the_mark()
    {
        _fixture.Choose(CommandId.ThemeDark);

        Assert.Equal(ThemeVariant.Dark, Application.Current!.ActualThemeVariant);
        Assert.True(_fixture.Item(CommandId.ThemeDark).IsChecked);
        Assert.False(_fixture.Item(CommandId.ThemeSystem).IsChecked);
    }

    [AvaloniaFact]
    public async Task Debug_log_file_keeps_its_mark_and_names_the_file()
    {
        _fixture.Choose(CommandId.DebugLogFile);
        await Wait.Until(() => Window.FindControl<TextBlock>("NoticeText")!.Text is not null);

        Assert.True(_fixture.Item(CommandId.DebugLogFile).IsChecked);
        Assert.Contains("qkeyhold.log", Window.FindControl<TextBlock>("NoticeText")!.Text);
    }

    [AvaloniaFact]
    public async Task A_warning_shows_a_link_that_opens_the_log()
    {
        var link = Window.FindControl<HyperlinkButton>("WarningLink")!;
        Assert.False(link.IsVisible);

        _fixture.Logs.CreateLogger("Test").LogWarning("odd");
        await Wait.Until(() => link.IsVisible);
        WindowFixture.Click(link);

        var log = Assert.IsType<TextWindow>(Assert.Single(Window.OwnedWindows));
        Assert.True(log.CanMinimize);
        Assert.EndsWith("odd", log.FindControl<TextBox>("Body")!.Text);
        Assert.False(link.IsVisible);
        log.Close();
    }

    [AvaloniaFact]
    public void The_busy_cursor_covers_ownedWindows_and_ones_opened_meanwhile()
    {
        Window.ShowText("first", "", atEnd: false);
        Window.SetBusy(true);
        Window.ShowText("second", "", atEnd: false);

        Assert.NotNull(Window.Cursor);
        Assert.All(Window.OwnedWindows, owned => Assert.Same(Window.Cursor, owned.Cursor));

        Window.SetBusy(false);

        Assert.Null(Window.Cursor);
        Assert.All(Window.OwnedWindows, owned => Assert.Null(owned.Cursor));
        foreach (var owned in Window.OwnedWindows.ToList())
        {
            owned.Close();
        }
    }

    [AvaloniaFact]
    public void On_macOS_the_menus_are_native_and_About_is_in_the_application_menu()
    {
        var window = new MainWindow(new MacTraits(), new UiActivity(), NullLoggerFactory.Instance);

        Assert.Null(window.FindControl<Decorator>("MenuHost")!.Child);
        Assert.Equal(
            ["File", "Entry", "View", "Window", "Help"],
            Labels(NativeMenu.GetMenu(window)!)
        );
        Assert.Equal(
            ["About QKeyhold", "-", "Preferences..."],
            Labels(NativeMenu.GetMenu(Application.Current!)!)
        );
    }

    [AvaloniaFact]
    public void On_macOS_a_shortcut_shows_with_Cmd()
    {
        Assert.Equal(
            new KeyGesture(Key.Q, KeyModifiers.Meta | KeyModifiers.Shift),
            MacMenuBar.Gesture(new KeyStroke(StrokeKey.Q, Shift: true))
        );
        Assert.Null(MacMenuBar.Gesture(null));
        Assert.All(Enum.GetValues<StrokeKey>(), key =>
            Assert.NotNull(MacMenuBar.Gesture(new KeyStroke(key)))
        );
        Assert.Equal(
            new KeyGesture(Key.C, KeyModifiers.Meta | KeyModifiers.Alt),
            MacMenuBar.Gesture(new KeyStroke(StrokeKey.C, Option: true))
        );
        Assert.Equal(
            new KeyGesture(Key.Tab, KeyModifiers.Control),
            MacMenuBar.Gesture(new KeyStroke(StrokeKey.Tab))
        );
    }

    [AvaloniaFact]
    public void The_built_menus_have_access_keys_and_the_shortcuts_of_the_table()
    {
        var keymap = Keymap.Defaults(mac: false);
        var menu = Assert.IsType<Menu>(Window.FindControl<Decorator>("MenuHost")!.Child);

        AccessKeys.Check(menu.Items.OfType<MenuItem>());
        Assert.Equal("Ctrl+Q", _fixture.Item(CommandId.Exit).Keys);
        foreach (var command in keymap.Bindings.Select(binding => binding.Command))
        {
            Assert.Equal(keymap.MenuText(command), _fixture.Item(command).Keys);
        }
    }

    [AvaloniaTheory]
    [InlineData(RawInputModifiers.Control, true)]
    [InlineData(RawInputModifiers.Control | RawInputModifiers.Shift, false)]
    [InlineData(RawInputModifiers.None, false)]
    public void Only_the_shortcut_of_Exit_closes_the_window(RawInputModifiers held, bool expected)
    {
        var closed = false;
        Window.Closed += (_, _) => closed = true;

        Window.KeyPressQwerty(PhysicalKey.Q, held);

        Assert.Equal(expected, closed);
    }

    [AvaloniaFact]
    public void The_shortcut_of_a_disabled_item_does_nothing()
    {
        var chosen = new List<CommandId>();
        Window.CommandChosen += chosen.Add;
        Assert.False(_fixture.Item(CommandId.Lock).IsEnabled);

        Window.KeyPressQwerty(PhysicalKey.L, RawInputModifiers.Control);

        Assert.Empty(chosen);
    }

    [AvaloniaFact]
    public void On_macOS_Option_shows_no_access_keys()
    {
        using var mac = new WindowFixture(new MacTraits());

        mac.Window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        mac.Window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);

        Assert.False(mac.Window.GetValue(AccessText.ShowAccessKeyProperty));
    }

    [AvaloniaFact]
    public void Alt_with_a_letter_opens_a_menu()
    {
        var menu = Assert.IsType<Menu>(Window.FindControl<Decorator>("MenuHost")!.Child);

        Window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        Window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Alt);

        Assert.True(menu.Items.OfType<MenuItem>().First().IsSubMenuOpen);
        menu.Close();
    }

    private static IEnumerable<string?> Labels(NativeMenu menu) =>
        menu.Items.OfType<NativeMenuItem>().Select(item => item.Header);
}
