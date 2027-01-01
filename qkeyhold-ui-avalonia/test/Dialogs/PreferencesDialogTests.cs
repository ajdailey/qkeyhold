using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using QKeyhold.App.Command;
using QKeyhold.App.Config;
using QKeyhold.App.I18n;
using QKeyhold.Ui.Dialogs;

namespace QKeyhold.Ui.Tests.Dialogs;

public sealed class PreferencesDialogTests
{
    [AvaloniaFact]
    public void It_shows_the_settings_and_gives_the_choice_back()
    {
        var current = new PrivacySettings(30, true, false, 60);
        PrivacySettings? chosen = null;
        var dialog = Show(current, choice => chosen = choice);
        Assert.Equal("30 minutes", Idle(dialog).SelectedItem);
        Assert.Equal("60 seconds", Clear(dialog).SelectedItem);
        AccessKeys.CheckControls(dialog);

        Idle(dialog).SelectedItem = Messages.Get(UiText.TimeNever);
        Clear(dialog).SelectedItem = "5 seconds";
        dialog.FindControl<CheckBox>("SleepBox")!.IsChecked = false;
        dialog.FindControl<CheckBox>("SessionBox")!.IsChecked = true;
        WindowFixture.Click(dialog.FindControl<Button>("OkButton")!);

        Assert.Equal(new PrivacySettings(0, false, true, 5), chosen);
        Assert.False(dialog.IsVisible);
    }

    /// <summary>A time that only the settings file has is not changed by an OK.</summary>
    [AvaloniaFact]
    public void A_time_of_the_settings_file_stays()
    {
        var current = new PrivacySettings(7, false, false, 0);
        PrivacySettings? chosen = null;
        var dialog = Show(current, choice => chosen = choice);
        Assert.Equal("7 minutes", Idle(dialog).SelectedItem);
        Assert.Equal(Messages.Get(UiText.TimeNever), Clear(dialog).SelectedItem);

        dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        if (chosen is null)
        {
            // Enter on a list opens it; the button is the other way.
            WindowFixture.Click(dialog.FindControl<Button>("OkButton")!);
        }

        Assert.Equal(current, chosen);
    }

    [AvaloniaFact]
    public void Escape_changes_nothing()
    {
        PrivacySettings? chosen = null;
        var dialog = Show(new PrivacySettings(), choice => chosen = choice);
        Idle(dialog).SelectedIndex = 0;

        dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);

        Assert.Null(chosen);
        Assert.False(dialog.IsVisible);
    }

    [AvaloniaFact]
    public async Task The_shortcut_opens_it_once_and_OK_saves()
    {
        using var fixture = new WindowFixture();
        fixture.Window.KeyPressQwerty(PhysicalKey.Comma, RawInputModifiers.Control);
        await Wait.Until(() => fixture.Window.OwnedWindows.Count == 1);
        fixture.Choose(CommandId.Preferences);
        var dialog = Assert.IsType<PreferencesDialog>(Assert.Single(fixture.Window.OwnedWindows));

        Idle(dialog).SelectedItem = Messages.Get(UiText.TimeOneMinute);
        WindowFixture.Click(dialog.FindControl<Button>("OkButton")!);

        await Wait.Until(() => fixture.Settings.Current.Privacy.IdleMinutes == 1);
    }

    private static PreferencesDialog Show(PrivacySettings current, Action<PrivacySettings> accepted)
    {
        var dialog = new PreferencesDialog(current, accepted);
        dialog.Show();
        dialog.UpdateLayout();
        return dialog;
    }

    private static ComboBox Idle(PreferencesDialog dialog) =>
        dialog.FindControl<ComboBox>("IdleBox")!;

    private static ComboBox Clear(PreferencesDialog dialog) =>
        dialog.FindControl<ComboBox>("ClearBox")!;
}
