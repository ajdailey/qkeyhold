namespace QKeyhold.App.View;

/// <summary>A column of the table.</summary>
public enum EntryColumn
{
    /// <summary>The title.</summary>
    Title,

    /// <summary>The user name.</summary>
    UserName,

    /// <summary>The address.</summary>
    Address,

    /// <summary>The day of the last change.</summary>
    Changed,
}

/// <summary>The order of the table. Entries without a value come last in both directions.</summary>
/// <param name="Column">The column it follows.</param>
/// <param name="IsDescending">Whether the largest comes first.</param>
public readonly record struct EntryOrder(EntryColumn Column, bool IsDescending = false);
