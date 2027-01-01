using System.Xml;
using Avalonia.Media;
using Avalonia.Platform;
using QKeyhold.App.View;

namespace QKeyhold.Ui.Icons;

/// <summary>The pictures of the standard icons, drawn for a square of 24 units.</summary>
internal static class StandardIcons
{
    /// <summary>The files, at the number of their icon.</summary>
    private static readonly string[] _names =
    [
        "key",
        "world",
        "alert-triangle",
        "server",
        "bookmark",
        "message-user",
        "puzzle",
        "notebook",
        "plug-connected",
        "id",
        "file-text",
        "camera",
        "broadcast",
        "keys",
        "bolt",
        "scan",
        "world-star",
        "disc",
        "device-desktop",
        "mail",
        "adjustments-horizontal",
        "clipboard-check",
        "file-plus",
        "device-tv",
        "bulb",
        "mailbox",
        "device-floppy",
        "drive",
        "question-mark",
        "terminal-lock",
        "terminal-2",
        "printer",
        "apps",
        "player-play",
        "settings",
        "network",
        "archive",
        "building-bank",
        "drive-window",
        "alarm",
        "mail-search",
        "flag",
        "memory-module",
        "trash",
        "note",
        "calendar-x",
        "info-circle",
        "package",
        "folder",
        "folder-open",
        "folder-box",
        "lock-open",
        "file-lock",
        "checkbox",
        "pencil",
        "photo",
        "book",
        "list",
        "user-key",
        "tool",
        "home",
        "star",
        "penguin",
        "feather",
        "apple",
        "school",
        "coins",
        "certificate",
        "device-mobile",
    ];

    private static readonly Geometry?[] _pictures = new Geometry?[StandardIcon.Count];

    /// <summary>The names of the files, for the test.</summary>
    internal static IReadOnlyList<string> Names => _names;

    /// <summary>Returns the lines of an icon. The first use reads its file. Call on the UI thread.</summary>
    /// <param name="number">From 0 to 68.</param>
    internal static Geometry Picture(int number) =>
        _pictures[number] ??= Geometry.Parse(Read(_names[number]));

    /// <summary>Joins the paths of a file. Its other elements draw nothing.</summary>
    private static string Read(string name)
    {
        using var file = AssetLoader.Open(
            new Uri($"avares://QKeyhold.Ui.Avalonia/icons/standard/{name}.svg")
        );
        using var reader = XmlReader.Create(
            file,
            new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }
        );
        var paths = new List<string>();
        while (reader.ReadToFollowing("path"))
        {
            // The set has an invisible square in each picture.
            if (reader.GetAttribute("stroke") != "none")
            {
                paths.Add(reader.GetAttribute("d")!);
            }
        }
        return string.Join(' ', paths);
    }
}
