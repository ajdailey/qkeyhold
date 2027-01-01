using Avalonia.Automation;
using Avalonia.Controls;
using QKeyhold.App.Config;
using QKeyhold.App.I18n;

namespace QKeyhold.Ui.Dialogs;

/// <summary>The times and events of the lock, and the time of the clipboard.</summary>
internal sealed partial class PreferencesDialog : Window
{
    private static readonly int[] _minutes = [0, 1, 2, 5, 10, 15, 30, 60];
    private static readonly int[] _seconds = [0, 5, 10, 15, 30, 60, 120];

    /// <summary>Creates the dialog with the defaults, for the designer.</summary>
    public PreferencesDialog()
        : this(new PrivacySettings(), _ => { }) { }

    /// <summary>Creates the dialog; the caller shows it.</summary>
    /// <param name="current">What it shows first. A time of the settings file beside the usual ones stays.</param>
    /// <param name="accepted">Called with the choice after OK.</param>
    internal PreferencesDialog(PrivacySettings current, Action<PrivacySettings> accepted)
    {
        InitializeComponent();
        Title = Messages.Get(UiText.PreferencesTitle);
        var minutes = Fill(IdleBox, _minutes, current.IdleMinutes, MinutesText);
        var seconds = Fill(ClearBox, _seconds, current.ClearSeconds, number =>
            Messages.Format(UiText.TimeSeconds, number)
        );
        Connect(IdleLabel, IdleBox, UiText.PreferencesIdle);
        Connect(ClearLabel, ClearBox, UiText.PreferencesClear);
        SleepBox.Content = Messages.Get(UiText.PreferencesSleep);
        SleepBox.IsChecked = current.LocksOnSleep;
        SessionBox.Content = Messages.Get(UiText.PreferencesSession);
        SessionBox.IsChecked = current.LocksWithSession;
        ClearHint.Text = Messages.Get(UiText.PreferencesClearHint);
        AutomationProperties.SetHelpText(ClearBox, ClearHint.Text);
        OkButton.Content = Messages.Get(UiText.ButtonOk);
        CancelButton.Content = Messages.Get(UiText.ButtonCancel);
        OkButton.Click += (_, _) =>
        {
            Close();
            accepted(
                new PrivacySettings(
                    minutes[IdleBox.SelectedIndex],
                    SleepBox.IsChecked == true,
                    SessionBox.IsChecked == true,
                    seconds[ClearBox.SelectedIndex]
                )
            );
        };
        CancelButton.Click += (_, _) => Close();
        Opened += (_, _) => IdleBox.Focus();
    }

    private static int[] Fill(ComboBox box, int[] usual, int current, Func<int, string> text)
    {
        // Never, which is 0, comes last.
        int[] choices =
        [
            .. usual.Append(current).Distinct().OrderBy(each => each == 0).ThenBy(each => each),
        ];
        box.ItemsSource = choices
            .Select(each => each == 0 ? Messages.Get(UiText.TimeNever) : text(each))
            .ToArray();
        box.SelectedIndex = Array.IndexOf(choices, current);
        return choices;
    }

    private static string MinutesText(int number) =>
        number == 1
            ? Messages.Get(UiText.TimeOneMinute)
            : Messages.Format(UiText.TimeMinutes, number);

    private static void Connect(Label label, ComboBox box, UiText text)
    {
        label.Content = Messages.Get(text);
        label.Target = box;
        AutomationProperties.SetName(box, Mnemonics.Plain(Messages.Get(text)));
    }
}
