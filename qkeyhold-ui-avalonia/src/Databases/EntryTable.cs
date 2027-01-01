using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using QKeyhold.App.Config;
using QKeyhold.App.I18n;
using QKeyhold.App.View;

namespace QKeyhold.Ui.Databases;

/// <summary>The entries of a group: headers, rows, and a line for a group without any.</summary>
internal sealed class EntryTable : Panel
{
    private readonly EntryHeader _header = new();
    private readonly Border _headerLine;
    private readonly ScrollViewer _scroll;
    private readonly TextBlock _empty = new()
    {
        Text = Messages.Get(UiText.EntriesEmpty),
        HorizontalAlignment = HorizontalAlignment.Center,
        Margin = new Thickness(16),
        IsVisible = false,
    };

    /// <summary>Creates an empty table.</summary>
    internal EntryTable()
    {
        _headerLine = new Border { Child = _header };
        _headerLine.Classes.Add("under");
        _scroll = new ScrollViewer
        {
            Content = List,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        _empty.Classes.Add("secondary");
        AutomationProperties.SetName(List, Messages.Get(UiText.EntriesTitle));
        // In the order of the Tab key.
        Children.AddRange([Search, _headerLine, _scroll, _empty]);
        Search.Left += GoToRows;
        _header.SortRequested += column => SortRequested?.Invoke(column);
        _header.Resized += Resize;
        _header.ResizeEnded += () => LayoutChanged?.Invoke(Settings);
    }

    /// <summary>Raised when the user chooses a column to sort by.</summary>
    internal event Action<EntryColumn>? SortRequested;

    /// <summary>Raised once the user has changed the width of a column.</summary>
    internal event Action<LayoutSettings>? LayoutChanged;

    /// <summary>The field for the search, above the headers.</summary>
    internal SearchBar Search { get; } = new();

    /// <summary>The rows.</summary>
    internal EntryList List { get; } = new();

    /// <summary>The headers.</summary>
    internal EntryHeader Header => _header;

    /// <summary>The widths of the settings.</summary>
    internal LayoutSettings Settings
    {
        get;
        set
        {
            field = value;
            _header.Settings = value;
            InvalidateMeasure();
        }
    } = new();

    /// <summary>Whether address and changed are hidden.</summary>
    internal bool IsNarrow
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                InvalidateMeasure();
            }
        }
    }

    /// <summary>Shows other rows, from the selected one or the first one on.</summary>
    internal void Show(IRows<EntryRow> rows, int? selected, EntryOrder order)
    {
        List.Show(rows, selected ?? -1);
        List.Offset = default;
        if (selected is { } row)
        {
            List.ScrollTo(row);
        }
        _header.Show(order);
        _empty.Text = Messages.Get(Search.HasText ? UiText.EntriesNotFound : UiText.EntriesEmpty);
        _empty.IsVisible = rows.Count == 0;
    }

    /// <summary>Drops every row and every text.</summary>
    internal void Clear()
    {
        List.Clear();
        _header.Show(null);
        _empty.IsVisible = false;
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        var widths = ColumnWidths.Fit(availableSize.Width, Settings, IsNarrow);
        (_header.Widths, List.Widths) = (widths, widths);
        Search.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        _headerLine.Measure(availableSize);
        var rest = Math.Max(
            0,
            availableSize.Height - Search.DesiredSize.Height - _headerLine.DesiredSize.Height
        );
        _scroll.Measure(new Size(availableSize.Width, rest));
        _empty.Measure(new Size(availableSize.Width, rest));
        return availableSize;
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var search = Math.Min(Search.DesiredSize.Height, finalSize.Height);
        Search.Arrange(new Rect(0, 0, finalSize.Width, search));
        var top = Math.Min(search + _headerLine.DesiredSize.Height, finalSize.Height);
        _headerLine.Arrange(new Rect(0, search, finalSize.Width, top - search));
        var body = new Rect(0, top, finalSize.Width, finalSize.Height - top);
        _scroll.Arrange(body);
        _empty.Arrange(body.WithHeight(Math.Min(body.Height, _empty.DesiredSize.Height)));
        return finalSize;
    }

    /// <summary>Escape in the table ends the search too.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (
            e is { Handled: false, Key: Key.Escape, KeyModifiers: KeyModifiers.None }
            && Search.HasText
        )
        {
            e.Handled = true;
            Search.Cancel();
        }
    }

    private void GoToRows()
    {
        List.TakeFocus();
        if (List.SelectedIndex < 0)
        {
            List.Choose(0);
        }
    }

    private void Resize(LayoutSettings settings) => Settings = settings.Bounded();
}
