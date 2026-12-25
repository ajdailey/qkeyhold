using Microsoft.Extensions.Logging;
using QKeyhold.App.Config;
using QKeyhold.App.View;
using QKeyhold.Core.Concurrency;

namespace QKeyhold.App.Controller;

/// <summary>
/// Saves changes on a worker, in the order they were made. Changes made while a save runs share the
/// next one. The user does not wait, so no busy cursor shows.
/// </summary>
/// <param name="workers">Runs the saves.</param>
/// <param name="ui">Posts a failure.</param>
/// <param name="settings">The settings.</param>
/// <param name="log">Receives an unexpected failure.</param>
/// <param name="failed">Called on the UI thread when a save failed.</param>
internal sealed class SettingsSaver(
    Workers workers,
    IUiDispatcher ui,
    SettingsStore settings,
    ILogger log,
    Action failed
)
{
    private readonly Lock _lock = new();
    private Func<Settings, Settings>? _pending;
    private bool _running;

    /// <summary>Saves a change. Callable from any thread.</summary>
    /// <param name="change">Returns the new settings from the current ones.</param>
    internal void Save(Func<Settings, Settings> change)
    {
        lock (_lock)
        {
            var earlier = _pending;
            _pending = earlier is null ? change : current => change(earlier(current));
            if (!_running)
            {
                _running = workers.TryStart("save-settings", _ => SaveAll());
            }
        }
    }

    private Task SaveAll()
    {
        while (true)
        {
            Func<Settings, Settings> change;
            lock (_lock)
            {
                if (_pending is null)
                {
                    _running = false;
                    return Task.CompletedTask;
                }
                change = _pending;
                _pending = null;
            }
            if (!TrySave(change))
            {
                ui.Post("settings-not-saved", failed);
            }
        }
    }

    /// <summary>Saves; a failure of one change must not end the saving of later ones.</summary>
    private bool TrySave(Func<Settings, Settings> change)
    {
        try
        {
            return settings.Update(change);
        }
        catch (Exception e)
        {
            log.LogError(e, "Saving the settings failed");
            return false;
        }
    }
}
