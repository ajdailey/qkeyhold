using QKeyhold.App.Config;
using QKeyhold.App.View;
using QKeyhold.Core.Storage;

namespace QKeyhold.App.Controller;

/// <summary>
/// The databases opened last. It asks no drive about them: one can be on a computer that is away. Confined
/// to the UI thread.
/// </summary>
/// <param name="places">Turns the addresses into references.</param>
/// <param name="saver">Saves the list.</param>
/// <param name="saved">The addresses from the settings, the newest first.</param>
internal sealed class RecentFiles(
    IDatabasePlaces places,
    SettingsSaver saver,
    IReadOnlyList<string> saved
)
{
    /// <summary>The longest address that is kept: the settings file has a limit.</summary>
    internal const int LongestAddress = 8192;

    private IReadOnlyList<DatabaseReference> _files =
    [
        .. saved.Select(places.Refer).OfType<DatabaseReference>(),
    ];

    /// <summary>Returns a file, or null when there is none.</summary>
    /// <param name="index">Its place in the list.</param>
    internal DatabaseReference? At(int index) =>
        (uint)index < (uint)_files.Count ? _files[index] : null;

    /// <summary>The files as the view shows them.</summary>
    internal IReadOnlyList<RecentFile> Show()
    {
        var names = _files.Select(file => DatabaseController.Clean(file.Name)).ToList();
        return
        [
            .. _files.Select(
                (file, i) =>
                    new RecentFile(
                        names[i],
                        names.Count(name =>
                            name.Equals(names[i], StringComparison.OrdinalIgnoreCase)
                        ) > 1
                            ? DatabaseController.Clean(places.FolderNameOf(file))
                            : null
                    )
            ),
        ];
    }

    /// <summary>Puts a file at the top and saves the list.</summary>
    /// <param name="file">The file.</param>
    internal void Add(DatabaseReference file)
    {
        var address = places.AddressText(file);
        if (address.Length > LongestAddress)
        {
            return;
        }
        _files =
        [
            .. _files
                .Where(each => places.AddressText(each) != address)
                .Prepend(file)
                .Take(SettingsStore.MostRecent),
        ];
        IReadOnlyList<string> addresses = [.. _files.Select(places.AddressText)];
        saver.Save(settings => settings with { Recent = addresses });
    }
}
