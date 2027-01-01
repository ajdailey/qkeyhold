using Avalonia;
using Avalonia.Input;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Ui.Icons;

namespace QKeyhold.Ui.Databases;

/// <summary>The rows of the table.</summary>
internal sealed class EntryList : RowPanel<EntryRow>
{
    /// <summary>The widths of the columns. Each line reads them.</summary>
    internal ColumnWidths Widths
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                foreach (var line in Children)
                {
                    line.InvalidateMeasure();
                }
            }
        }
    }

    /// <summary>Raised with row and column when the user wants a copy of a cell.</summary>
    internal event Action<int, EntryColumn>? CellCopyRequested;

    private protected override RowView Create() => new EntryLine(this);

    /// <inheritdoc/>
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        // The press before has selected the row.
        if (
            e.ClickCount == 2
            && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            && IndexAt(e.GetPosition(this)) is { } index
            && ColumnAt(e.GetPosition(this).X) is { } column and not EntryColumn.Title
        )
        {
            e.Handled = true;
            CellCopyRequested?.Invoke(index, column);
        }
        base.OnPointerPressed(e);
    }

    private EntryColumn? ColumnAt(double x) =>
        Enum.GetValues<EntryColumn>()
            .Select(column => (EntryColumn?)column)
            .FirstOrDefault(column =>
                x >= Widths.Start((int)column!) && x < Widths.Start((int)column + 1)
            );
}

/// <summary>The line of an entry.</summary>
internal sealed class EntryLine : RowView<EntryRow>
{
    /// <summary>The place of the title, after the icon.</summary>
    internal const double TitleStart = 36;

    /// <summary>The space at the start of the other columns.</summary>
    internal const double Gap = 8;

    private static readonly UiText[] _labels =
    [
        UiText.ColumnUserName,
        UiText.ColumnAddress,
        UiText.ColumnChanged,
    ];

    private readonly EntryList _list;
    private readonly IconView _icon = new(16);
    private readonly TextCell[] _cells = [new(), new(), new(), new()];
    private bool _isExpired;

    /// <summary>Creates an empty line.</summary>
    /// <param name="list">Has the widths of the columns.</param>
    internal EntryLine(EntryList list)
    {
        _list = list;
        _cells[3].Classes.Add("secondary");
        Children.Add(_icon);
        Children.AddRange(_cells);
    }

    /// <inheritdoc/>
    internal override string Spoken =>
        Index < 0
            ? ""
            : string.Join(
                ", ",
                _labels
                    .Select((label, i) => (Label: Messages.Get(label), Text: _cells[i + 1].Spoken))
                    .Where(cell => cell.Text.Length > 0)
                    .Select(cell => $"{cell.Label}: {cell.Text}")
                    .Prepend(_isExpired ? Messages.Get(UiText.EntryExpired) : "")
                    .Prepend(_cells[0].Spoken)
                    .Where(text => text.Length > 0)
            );

    /// <inheritdoc/>
    internal override void Clear()
    {
        base.Clear();
        foreach (var cell in _cells)
        {
            cell.Clear();
        }
        (_icon.Picture, _isExpired) = (null, false);
    }

    private protected override void Show(EntryRow row)
    {
        _icon.Picture = StandardIcons.Picture(row.Icon);
        _isExpired = row.IsExpired;
        _cells[0].Show(row.Title, row.IsExpired);
        _cells[1].Show(row.UserName);
        _cells[2].Show(row.Address);
        _cells[3].Show(new ShownText(row.Changed));
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        _icon.Measure(availableSize);
        for (var i = 0; i < _cells.Length; i++)
        {
            _cells[i].Measure(new Size(Room(i), availableSize.Height));
        }
        return availableSize;
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        GroupLine.Place(_icon, 10, _icon.Width, finalSize.Height);
        for (var i = 0; i < _cells.Length; i++)
        {
            var start = _list.Widths.Start(i) + (i == 0 ? TitleStart : Gap);
            GroupLine.Place(_cells[i], start, Room(i), finalSize.Height);
        }
        return finalSize;
    }

    private double Room(int column) =>
        Math.Max(0, _list.Widths.Width(column) - (column == 0 ? TitleStart + Gap : Gap * 2));
}
