using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using QKeyhold.App.Config;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Ui.Icons;

namespace QKeyhold.Ui.Databases;

/// <summary>
/// The headers of the columns with the dividers between them. The Tab key stops here once: the arrow keys go
/// from one to the next, and with Shift they change the width.
/// </summary>
internal sealed class EntryHeader : Panel
{
    private const double _keyStep = 16;

    private static readonly UiText[] _labels =
    [
        UiText.ColumnTitle,
        UiText.ColumnUserName,
        UiText.ColumnAddress,
        UiText.ColumnChanged,
    ];

    private readonly Button[] _buttons = new Button[_labels.Length];
    private readonly IconView[] _marks = new IconView[_labels.Length];

    /// <summary>The divider at the start of each column but the first.</summary>
    private readonly Divider[] _dividers = new Divider[_labels.Length - 1];

    /// <summary>The widths when a divider starts to move.</summary>
    private ColumnWidths _from;

    /// <summary>Creates the headers.</summary>
    internal EntryHeader()
    {
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Once);
        for (var i = 0; i < _labels.Length; i++)
        {
            AddButton(i);
        }
        for (var i = 0; i < _dividers.Length; i++)
        {
            AddDivider(i);
        }
    }

    /// <summary>Raised when the user chooses a column to sort by.</summary>
    internal event Action<EntryColumn>? SortRequested;

    /// <summary>Raised while the user changes the width of columns.</summary>
    internal event Action<LayoutSettings>? Resized;

    /// <summary>Raised once the user has changed it.</summary>
    internal event Action? ResizeEnded;

    /// <summary>The widths that show.</summary>
    internal ColumnWidths Widths
    {
        get;
        set
        {
            field = value;
            InvalidateMeasure();
        }
    }

    /// <summary>The widths of the settings, which <see cref="Resized"/> changes.</summary>
    internal LayoutSettings Settings { get; set; } = new();

    /// <summary>Shows by which column the rows are sorted.</summary>
    /// <param name="order">The order, or null without rows.</param>
    internal void Show(EntryOrder? order)
    {
        for (var i = 0; i < _buttons.Length; i++)
        {
            var isSorted = order?.Column == (EntryColumn)i;
            var isDown = isSorted && order!.Value.IsDescending;
            _marks[i].IsVisible = isSorted;
            _marks[i].Picture = isDown ? Signs.Open : Signs.Up;
            AutomationProperties.SetItemStatus(
                _buttons[i],
                isSorted ? Messages.Get(isDown ? UiText.SortedDown : UiText.SortedUp) : null
            );
        }
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        var height = 0.0;
        for (var i = 0; i < _buttons.Length; i++)
        {
            _buttons[i].Measure(new Size(Widths.Width(i), availableSize.Height));
            height = Math.Max(height, _buttons[i].DesiredSize.Height);
        }
        foreach (var divider in _dividers)
        {
            divider.Measure(availableSize);
        }
        return new Size(Widths.Start(_labels.Length), height);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        for (var i = 0; i < _buttons.Length; i++)
        {
            // A hidden column has no header that the keyboard could reach.
            _buttons[i].IsVisible = i == 0 || Widths.Width(i) > 0;
            _buttons[i].Arrange(new Rect(Widths.Start(i), 0, Widths.Width(i), finalSize.Height));
        }
        for (var i = 0; i < _dividers.Length; i++)
        {
            _dividers[i].IsVisible = Widths.Width(i + 1) > 0;
            var start = Widths.Start(i + 1) - (Divider.Grip / 2);
            _dividers[i].Arrange(new Rect(start, 0, Divider.Grip, finalSize.Height));
        }
        return finalSize;
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var column = Array.FindIndex(_buttons, button => button.IsFocused);
        if (e.Handled || column < 0 || e.Key is not (Key.Left or Key.Right))
        {
            return;
        }
        var way = e.Key == Key.Right ? 1 : -1;
        if (e.KeyModifiers == KeyModifiers.Shift)
        {
            e.Handled = true;
            _from = Widths;
            Widen(column, way * _keyStep);
            ResizeEnded?.Invoke();
        }
        else if (e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            if (_buttons.ElementAtOrDefault(column + way) is { IsVisible: true } next)
            {
                next.Focus(NavigationMethod.Directional);
            }
        }
    }

    private void AddButton(int column)
    {
        var mark = new IconView(12) { IsVisible = false };
        var content = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = Messages.Get(_labels[column]) },
                mark,
            },
        };
        var button = new Button
        {
            Content = content,
            Padding = new Thickness(column == 0 ? EntryLine.TitleStart : EntryLine.Gap, 5, 2, 5),
        };
        button.Classes.Add("header");
        button.Click += (_, _) => SortRequested?.Invoke((EntryColumn)column);
        AutomationProperties.SetName(button, Messages.Get(_labels[column]));
        AutomationProperties.SetIsColumnHeader(button, true);
        (_buttons[column], _marks[column]) = (button, mark);
        Children.Add(button);
    }

    private void AddDivider(int index)
    {
        var divider = new Divider(isUpright: true, name: null);
        divider.Started += () => _from = Widths;
        divider.Moved += way => Move(index, way);
        divider.Ended += () => ResizeEnded?.Invoke();
        _dividers[index] = divider;
        Children.Add(divider);
    }

    /// <summary>Moves a border: the column on the left grows by what the one on the right loses.</summary>
    private void Move(int index, double way)
    {
        var (left, right) = (_from.Width(index), _from.Width(index + 1));
        var bounded = Math.Clamp(
            way,
            Math.Min(0, LayoutSettings.Smallest - left),
            Math.Max(0, right - LayoutSettings.Smallest)
        );
        var changed = With(Settings, index + 1, right - bounded);
        // The title has no width of its own.
        Resized?.Invoke(index == 0 ? changed : With(changed, index, left + bounded));
    }

    /// <summary>Changes one column at the cost of the title.</summary>
    private void Widen(int column, double by)
    {
        if (column > 0)
        {
            Resized?.Invoke(With(Settings, column, _from.Width(column) + by));
        }
    }

    private static LayoutSettings With(LayoutSettings settings, int column, double width)
    {
        var rounded = (int)Math.Round(width);
        return (EntryColumn)column switch
        {
            EntryColumn.UserName => settings with { UserNameWidth = rounded },
            EntryColumn.Address => settings with { AddressWidth = rounded },
            EntryColumn.Changed => settings with { ChangedWidth = rounded },
            _ => settings,
        };
    }
}
