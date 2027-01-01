namespace QKeyhold.Core.Storage;

/// <summary>
/// Turns the places of databases into text and back, for the list of recent files. Nothing here looks at a
/// place or contacts another computer, so it is quick.
/// </summary>
public interface IDatabasePlaces
{
    /// <summary>Makes a reference of an address, which the user or the settings give.</summary>
    /// <param name="address">A text of <see cref="AddressText"/>, or the full path of a file.</param>
    /// <returns>Null when no database can be there. Whether one is, only the store tells.</returns>
    DatabaseReference? Refer(string address);

    /// <summary>The text that <see cref="Refer"/> makes the same reference of. It is private.</summary>
    /// <param name="database">A reference of this store.</param>
    string AddressText(DatabaseReference database);

    /// <summary>
    /// The folder of a database, for the user. Untrusted: clean it with <c>HostText</c> to show it.
    /// </summary>
    /// <param name="database">A reference of this store.</param>
    string FolderNameOf(DatabaseReference database);
}
