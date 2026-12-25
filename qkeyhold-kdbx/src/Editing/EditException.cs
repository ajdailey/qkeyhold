namespace QKeyhold.Kdbx.Editing;

/// <summary>An edit that was not made. The database is as before.</summary>
/// <param name="error">Why.</param>
public sealed class EditException(EditError error) : Exception(error.ToString())
{
    /// <summary>Why the edit was not made.</summary>
    public EditError Error { get; } = error;
}

/// <summary>Why an edit was not made.</summary>
public enum EditError
{
    /// <summary>The database is open for reading only.</summary>
    ReadOnly,

    /// <summary>
    /// A text holds a character the format cannot store, which <see cref="KdbxEditor.IsStorable"/>
    /// tells, or a name is empty.
    /// </summary>
    InvalidText,

    /// <summary>A number, a choice or an image is none the format has.</summary>
    InvalidValue,

    /// <summary>The database would be larger than this program can open.</summary>
    TooLarge,

    /// <summary>
    /// Something would be nested deeper than this program reads. A file can hold groups at a level where an
    /// edit has no room.
    /// </summary>
    TooDeep,

    /// <summary>The entry, version, group, field, attachment, item or icon is not in the database.</summary>
    NotFound,

    /// <summary>The name is there already.</summary>
    NameExists,

    /// <summary>A group would be moved into itself or a group below it.</summary>
    InsideItself,

    /// <summary>The root group cannot be moved or deleted.</summary>
    RootGroup,
}
