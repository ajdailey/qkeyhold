using QKeyhold.App.View;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;

namespace QKeyhold.App.Browse;

/// <summary>Reads the value of a field for one action: to copy it or to show it.</summary>
internal static class EntryFields
{
    /// <summary>Reads a field the user names.</summary>
    /// <param name="list">The list.</param>
    /// <param name="entry">The entry.</param>
    /// <param name="place">The field.</param>
    /// <param name="cancel">Ends the work.</param>
    /// <returns>
    /// The receiver disposes it. Empty when the entry does not have the field, null when the list is out of
    /// date.
    /// </returns>
    /// <exception cref="ObjectDisposedException">The database was disposed.</exception>
    internal static SecretText? Read(
        DatabaseList list,
        EntryItem entry,
        FieldPlace place,
        CancellationToken cancel
    )
    {
        if (list.Describe(entry, cancel) is not { } details)
        {
            return null;
        }
        var field = place.Kind switch
        {
            FieldKind.Password => details.PasswordField,
            FieldKind.UserName => details.UserNameField,
            FieldKind.Address => details.AddressField,
            FieldKind.Notes => details.NotesField,
            _ => details.Fields.ElementAtOrDefault(place.Index),
        };
        return field is null ? new SecretText([]) : Read(list, field);
    }

    /// <summary>Reads a field of an entry.</summary>
    /// <param name="list">The list.</param>
    /// <param name="field">The field.</param>
    /// <returns>The receiver disposes it. Null when the list is out of date.</returns>
    /// <exception cref="ObjectDisposedException">The database was disposed.</exception>
    internal static SecretText? Read(DatabaseList list, FieldItem field) => list.ReadField(field);
}
