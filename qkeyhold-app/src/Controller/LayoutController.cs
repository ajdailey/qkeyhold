using QKeyhold.App.Command;
using QKeyhold.App.Config;
using QKeyhold.App.View;

namespace QKeyhold.App.Controller;

/// <summary>Applies and saves the layout of the open databases. Runs on the UI thread.</summary>
internal sealed class LayoutController
{
    private readonly IMainView _window;
    private readonly IDatabasesView _view;
    private readonly SettingsSaver _saver;
    private LayoutSettings _layout;

    /// <summary>Applies the saved layout and follows the view.</summary>
    /// <param name="window">Marks the menu items.</param>
    /// <param name="view">Has the layout.</param>
    /// <param name="saver">Saves changes.</param>
    /// <param name="saved">The saved layout.</param>
    internal LayoutController(
        IMainView window,
        IDatabasesView view,
        SettingsSaver saver,
        LayoutSettings saved
    )
    {
        (_window, _view, _saver, _layout) = (window, view, saver, saved);
        view.LayoutChanged += sizes => Save(sizes with { Details = _layout.Details });
        Show();
    }

    /// <summary>Moves the details.</summary>
    /// <param name="place">Where to.</param>
    internal void Move(DetailsPlace place)
    {
        Save(_layout with { Details = place });
        Show();
    }

    private void Save(LayoutSettings layout)
    {
        var bounded = layout.Bounded();
        if (bounded != _layout)
        {
            _layout = bounded;
            _saver.Save(settings => settings with { Layout = bounded });
        }
    }

    private void Show()
    {
        _view.SetLayout(_layout);
        _window.SetMark(CommandId.DetailsRight, _layout.Details == DetailsPlace.Right);
        _window.SetMark(CommandId.DetailsBelow, _layout.Details == DetailsPlace.Below);
    }
}
