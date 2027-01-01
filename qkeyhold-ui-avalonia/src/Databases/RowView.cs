using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;

namespace QKeyhold.Ui.Databases;

/// <summary>One line of a <see cref="RowPanel"/>, which shows another row after each scroll.</summary>
internal abstract class RowView : Panel
{
    /// <summary>Creates an empty line.</summary>
    protected RowView() => KeyboardNavigation.SetIsTabStop(this, false);

    /// <summary>The row it shows, or -1.</summary>
    internal int Index { get; private protected set; } = -1;

    /// <summary>Whether it is the selected row.</summary>
    internal bool IsSelected
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                PseudoClasses.Set(":selected", value);
            }
        }
    }

    /// <summary>What a screen reader says, made when it asks.</summary>
    internal abstract string Spoken { get; }

    /// <summary>Drops every text.</summary>
    internal virtual void Clear() => (Index, IsSelected) = (-1, false);

    /// <summary>Makes the line the one that the Tab key and a screen reader find.</summary>
    /// <param name="isStop">True for the selected row.</param>
    internal void SetStop(bool isStop)
    {
        Focusable = isStop;
        KeyboardNavigation.SetIsTabStop(this, isStop);
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new RowPeer(this);
}

/// <summary>A line for one kind of row.</summary>
/// <typeparam name="TRow">What the row has.</typeparam>
internal abstract class RowView<TRow> : RowView
{
    /// <summary>Shows a row. It keeps no more of it than what it shows.</summary>
    /// <param name="index">Its place.</param>
    /// <param name="row">The row.</param>
    internal void Show(int index, TRow row)
    {
        Index = index;
        Show(row);
    }

    /// <summary>Shows a row.</summary>
    private protected abstract void Show(TRow row);
}
