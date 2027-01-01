using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using QKeyhold.App.Config;
using QKeyhold.App.I18n;

namespace QKeyhold.Ui.Databases;

/// <summary>
/// Groups, entries and details with the dividers between them. While the database is locked, a form takes
/// the place of the entries, and the empty panes stay only in a wide window.
/// </summary>
internal sealed class BrowsePanes : Panel
{
    private readonly Divider _groupsEdge = new(true, Messages.Get(UiText.DividerGroups));
    private readonly Divider _rightEdge = new(true, Messages.Get(UiText.DividerDetails));
    private readonly Divider _lowerEdge = new(false, Messages.Get(UiText.DividerDetails));
    private readonly Border _groupsPane;
    private readonly Border _detailsPane;
    private PaneSizes _shown;
    private PaneSizes _from;

    /// <summary>Creates the panes with a form in front of the entries.</summary>
    /// <param name="form">The form.</param>
    internal BrowsePanes(Control form)
    {
        Form = form;
        var heading = new TextBlock
        {
            Text = Messages.Get(UiText.GroupsTitle),
            Margin = new Thickness(12, 12, 12, 8),
        };
        heading.Classes.Add("heading");
        DockPanel.SetDock(heading, Dock.Top);
        AutomationProperties.SetName(Groups, Messages.Get(UiText.GroupsTitle));
        var groups = new ScrollViewer
        {
            Content = Groups,
            HorizontalScrollBarVisibility = Avalonia
                .Controls
                .Primitives
                .ScrollBarVisibility
                .Disabled,
        };
        _groupsPane = new Border { Child = new DockPanel { Children = { heading, groups } } };
        _groupsPane.Classes.Add("pane");
        _detailsPane = new Border { Child = Details };
        _detailsPane.Classes.Add("pane");
        // In the order of the Tab key.
        Children.AddRange([
            _groupsPane,
            _groupsEdge,
            Entries,
            Form,
            _rightEdge,
            _lowerEdge,
            _detailsPane,
        ]);
        Entries.LayoutChanged += Change;
        Connect(_groupsEdge, way =>
            Settings with
            {
                GroupsWidth = Size(_from.Groups + way, Bounds.Width),
            }
        );
        Connect(_rightEdge, way =>
            Settings with
            {
                DetailsWidth = Size(_from.Details - way, Bounds.Width),
            }
        );
        Connect(_lowerEdge, way =>
            Settings with
            {
                DetailsHeight = Size(_from.Details - way, Bounds.Height),
            }
        );
        ShowForm(true);
    }

    /// <summary>Raised once the user has changed a size.</summary>
    internal event Action<LayoutSettings>? LayoutChanged;

    /// <summary>The form in place of the entries.</summary>
    internal Control Form { get; }

    /// <summary>The tree.</summary>
    internal GroupTree Groups { get; } = new();

    /// <summary>The table.</summary>
    internal EntryTable Entries { get; } = new();

    /// <summary>The details.</summary>
    internal DetailsPane Details { get; } = new();

    /// <summary>Whether the empty panes show beside the form.</summary>
    internal bool HasPanesBesideForm
    {
        get;
        set
        {
            field = value;
            InvalidateMeasure();
        }
    }

    /// <summary>Layout and sizes.</summary>
    internal LayoutSettings Settings
    {
        get;
        set
        {
            field = value;
            Entries.Settings = value;
            InvalidateMeasure();
            InvalidateArrange();
        }
    } = new();

    private bool IsBelow => Settings.Details == DetailsPlace.Below;

    /// <summary>Shows the form or the entries.</summary>
    /// <param name="isForm">True for the form.</param>
    internal void ShowForm(bool isForm)
    {
        (Form.IsVisible, Entries.IsVisible, Details.HasHint) = (isForm, !isForm, !isForm);
        _groupsPane.IsEnabled = !isForm;
        InvalidateMeasure();
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        var isForm = Form.IsVisible;
        var hasPanes =
            !isForm || (HasPanesBesideForm && !IsBelow && availableSize.Width >= PaneSizes.Narrow);
        _groupsPane.IsVisible = _detailsPane.IsVisible = hasPanes;
        _groupsEdge.IsVisible = hasPanes;
        _rightEdge.IsVisible = hasPanes && !IsBelow;
        _lowerEdge.IsVisible = hasPanes && IsBelow;
        // Nothing to size without content.
        _groupsEdge.IsEnabled = _rightEdge.IsEnabled = !isForm;
        Entries.IsNarrow = !IsBelow && availableSize.Width < PaneSizes.Narrow;
        Details.IsWide = IsBelow;
        _shown = hasPanes
            ? PaneSizes.Fit(availableSize.Width, availableSize.Height, Settings)
            : default;
        foreach (var (control, place) in Places(availableSize))
        {
            control.Measure(place.Size);
        }
        return availableSize;
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var (control, place) in Places(finalSize))
        {
            control.Arrange(place);
        }
        return finalSize;
    }

    /// <summary>Keeps a part between the smallest size and all but that of the others.</summary>
    private static int Size(double size, double whole) =>
        (int)
            Math.Round(
                Math.Clamp(size, LayoutSettings.Smallest, Math.Max(LayoutSettings.Smallest, whole))
            );

    private IEnumerable<(Control Control, Rect Place)> Places(Size size)
    {
        var (groups, details) = (_shown.Groups, _shown.Details);
        var grip = Divider.Grip / 2;
        var middle = Math.Max(0, size.Width - groups - (IsBelow ? 0 : details));
        var height = Math.Max(0, size.Height - (IsBelow ? details : 0));
        yield return (_groupsPane, new Rect(0, 0, groups, size.Height));
        yield return (Entries, new Rect(groups, 0, middle, height));
        yield return (Form, new Rect(groups, 0, middle, height));
        yield return (
            _detailsPane,
            IsBelow
                ? new Rect(groups, height, middle, details)
                : new Rect(groups + middle, 0, details, size.Height)
        );
        yield return (_groupsEdge, new Rect(groups - grip, 0, Divider.Grip, size.Height));
        yield return (_rightEdge, new Rect(groups + middle - grip, 0, Divider.Grip, size.Height));
        yield return (_lowerEdge, new Rect(groups, height - grip, middle, Divider.Grip));
    }

    private void Connect(Divider edge, Func<double, LayoutSettings> move)
    {
        // The dividers lie on the borders of the panes, so they are in front.
        edge.ZIndex = 1;
        edge.Started += () => _from = _shown;
        edge.Moved += way => Settings = move(way).Bounded();
        edge.Ended += () => LayoutChanged?.Invoke(Settings);
    }

    private void Change(LayoutSettings settings)
    {
        Settings = settings;
        LayoutChanged?.Invoke(settings);
    }
}
