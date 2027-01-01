using QKeyhold.App.Config;
using QKeyhold.App.View;

namespace QKeyhold.App.Controller;

/// <summary>Shows, applies and saves the preferences. Runs on the UI thread.</summary>
/// <param name="view">Shows the dialog.</param>
/// <param name="saver">Saves a change.</param>
/// <param name="saved">The saved preferences.</param>
internal sealed class PreferencesController(
    IMainView view,
    SettingsSaver saver,
    PrivacySettings saved
)
{
    /// <summary>Raised after a change.</summary>
    internal event Action? Changed;

    /// <summary>The preferences that count now; the save follows on a worker.</summary>
    internal PrivacySettings Current { get; private set; } = saved;

    /// <summary>Opens the dialog.</summary>
    internal void Show() => view.ShowPreferences(Current, chosen =>
        {
            if (chosen != Current)
            {
                Current = chosen;
                saver.Save(settings => settings with { Privacy = chosen });
                Changed?.Invoke();
            }
        });
}
