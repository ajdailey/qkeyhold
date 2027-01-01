using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using QKeyhold.App.I18n;
using QKeyhold.App.View;

namespace QKeyhold.Ui.Databases;

/// <summary>
/// The details of the selected entry. The values cannot be selected: a copy has to go through a button or
/// command that clears the clipboard later.
/// </summary>
internal sealed class DetailsPane : Panel
{
    private readonly TextBlock _heading = new() { Text = Messages.Get(UiText.DetailsTitle) };
    private readonly TextBlock _hint = new()
    {
        Text = Messages.Get(UiText.DetailsEmpty),
        TextWrapping = TextWrapping.Wrap,
    };
    private readonly StackPanel _start;
    private readonly ScrollViewer _scroll;
    private DetailsParts? _parts;

    /// <summary>Creates a pane without an entry.</summary>
    internal DetailsPane()
    {
        _heading.Classes.Add("heading");
        _hint.Classes.Add("secondary");
        _start = new StackPanel { Margin = new Thickness(12), Spacing = 8 };
        _start.Children.AddRange([_heading, _hint]);
        _scroll = new ScrollViewer
        {
            Focusable = true,
            IsVisible = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        _scroll.Classes.Add("details");
        AutomationProperties.SetName(_scroll, Messages.Get(UiText.DetailsTitle));
        Children.AddRange([_start, _scroll]);
    }

    /// <summary>Raised when the user wants a copy of a field.</summary>
    internal event Action<FieldPlace>? CopyRequested;

    /// <summary>Raised when the user wants to see a hidden field or to hide it again.</summary>
    internal event Action<FieldPlace>? ShowRequested;

    /// <summary>The parts of the entry, or null.</summary>
    internal DetailsParts? Parts => _parts;

    /// <summary>Whether the pane is low and wide, which has room for two columns.</summary>
    internal bool IsWide
    {
        get;
        set
        {
            field = value;
            _parts?.IsWide = value;
        }
    }

    /// <summary>Whether to ask for a selection; not while the database is locked.</summary>
    internal bool HasHint
    {
        get => _hint.IsVisible;
        set => _hint.IsVisible = value;
    }

    /// <summary>Shows an entry.</summary>
    /// <param name="details">What to show.</param>
    internal void Show(DetailsForm details)
    {
        Clear();
        _parts = new DetailsParts(
            details,
            place => CopyRequested?.Invoke(place),
            place => ShowRequested?.Invoke(place)
        )
        {
            IsWide = IsWide,
        };
        _scroll.Content = _parts;
        (_start.IsVisible, _scroll.IsVisible) = (false, true);
    }

    /// <summary>Drops the entry and every text of it.</summary>
    internal void Clear()
    {
        if (_parts is null)
        {
            return;
        }
        var parts = _parts;
        _parts = null;
        parts.HideValue();
        foreach (var each in parts.GetVisualDescendants().ToList())
        {
            // The toolkit can hold a control for a while after it was removed, but then without its text.
            if (each is TextCell cell)
            {
                cell.Clear();
            }
            else if (each is NotesView notes)
            {
                notes.Clear();
            }
            else if (each is TextBlock text)
            {
                text.Text = null;
            }
        }
        _scroll.Content = null;
        _scroll.Offset = default;
        (_start.IsVisible, _scroll.IsVisible) = (true, false);
    }

    /// <summary>The scroll viewer knows the other keys itself.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (
            e is { Handled: false, KeyModifiers: KeyModifiers.None, Key: Key.Home or Key.End }
            && _scroll.IsFocused
        )
        {
            e.Handled = true;
            _scroll.Offset = new Vector(0, e.Key == Key.Home ? 0 : _scroll.Extent.Height);
        }
    }
}
