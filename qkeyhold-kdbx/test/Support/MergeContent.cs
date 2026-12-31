using System.Globalization;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>
/// What a mock database holds, as lines of text in an order of their own: two databases with the same lines
/// have the same content for a user. It is written without the code of the merge. Left out are the order of
/// groups and entries, the traces of use and the key.
/// </summary>
internal static class MergeContent
{
    private static readonly string[] _standard = ["Title", "UserName", "Password", "URL", "Notes"];

    /// <param name="database">The database.</param>
    /// <param name="root">The UUID to show for the root group, or null for its own.</param>
    /// <param name="hasTraces">Whether the times of the last moves count.</param>
    /// <param name="hasHistory">Whether the earlier versions count.</param>
    internal static List<string> Of(
        KdbxDatabase database,
        Guid? root = null,
        bool hasTraces = true,
        bool hasHistory = true
    )
    {
        var meta = database.Meta;
        var rootId = root ?? database.Root.Group.Id;
        List<string> lines =
        [
            $"name {meta.DatabaseName} {Time(meta.DatabaseNameChanged)}",
            $"description {meta.DatabaseDescription} {Time(meta.DatabaseDescriptionChanged)}",
            $"user {meta.DefaultUserName} {Time(meta.DefaultUserNameChanged)}",
            $"color {meta.Color} limits {meta.HistoryMaxItems} {meta.HistoryMaxSize}",
            $"days {meta.MaintenanceHistoryDays} {meta.MasterKeyChangeRec} {meta.MasterKeyChangeForce}",
            $"bin {meta.RecycleBinEnabled} {meta.RecycleBin}"
                + (hasTraces ? $" {Time(meta.RecycleBinChanged)}" : ""),
            $"templates {meta.EntryTemplatesGroup}",
            .. (meta.CustomIcons?.Items ?? []).Select(icon =>
                $"icon {icon.Id} {icon.Name} {Convert.ToHexString(icon.Data!.Bytes())}"
            ),
            .. Data("database", meta.CustomData),
            .. (database.Root.DeletedObjects?.Items ?? []).Select(note =>
                $"deleted {note.Id} {Time(note.DeletionTime)}"
            ),
        ];
        var open = new Stack<(KdbxGroup, Guid?)>([(database.Root.Group, null)]);
        while (open.TryPop(out var next))
        {
            var (group, parent) = next;
            var id = parent is null ? rootId : group.Id;
            lines.Add(
                $"group {id} in {parent} {Place(group.Times)} {group.Name}|{group.Notes}|{group.Icon ?? 0}"
                    + $"|{group.CustomIcon}|{Tags(group.Tags)}|{group.DefaultAutoTypeSequence}"
                    + $"|{group.EnableAutoType ?? KdbxInherited.Inherit}"
                    + $"|{group.EnableSearching ?? KdbxInherited.Inherit}|{Time(group.Times?.Modified)}"
            );
            lines.AddRange(Data($"group {id}", group.CustomData));
            lines.AddRange(
                group.Entries.Select(entry =>
                    $"entry {entry.Id} in {id} {Place(entry.Times)} {Version(entry, hasHistory)}"
                )
            );
            foreach (var below in group.Groups)
            {
                open.Push((below, id));
            }
        }
        lines.Sort(StringComparer.Ordinal);
        return lines;

        string Place(KdbxTimes? times) => hasTraces ? $"since {Time(times?.LocationChanged)}" : "";
    }

    /// <summary>The versions of every entry, without where they are.</summary>
    /// <param name="database">The database.</param>
    /// <param name="gone">Icons that a merge deleted, which count as none.</param>
    internal static HashSet<(Guid Id, string Content)> Versions(
        KdbxDatabase database,
        IReadOnlySet<Guid> gone
    ) =>
        [
            .. database
                .Root.Group.AllVersions()
                .Select(version =>
                    (
                        version.Id!.Value,
                        Content(version)
                            .Replace(
                                version.CustomIcon is { } icon && gone.Contains(icon)
                                    ? $"{icon}"
                                    : "\0",
                                $"{version.Icon ?? 0}",
                                StringComparison.Ordinal
                            )
                    )
                ),
        ];

    internal static string Content(KdbxEntry entry) =>
        string.Join(
            "|",
            [
                .. entry
                    .Fields.Where(field =>
                        !_standard.Contains(field.Key) || field.Value?.Length > 0
                    )
                    .OrderBy(field => field.Key, StringComparer.Ordinal)
                    .Select(field =>
                        $"{field.Key}={(field.Value is null ? "" : field.Value.Text())}"
                    ),
                .. entry
                    .Attachments.OrderBy(each => each.Name, StringComparer.Ordinal)
                    .Select(each => $"@{each.Name}={Convert.ToHexString(each.Content!.Bytes())}"),
                .. Data("", entry.CustomData),
                entry.CustomIcon is { } icon && icon != Guid.Empty
                    ? $"{icon}"
                    : $"{entry.Icon ?? 0}",
                Tags(entry.Tags),
                $"{entry.OverrideUrl}/{entry.ForegroundColor}/{entry.BackgroundColor}",
                entry.Times?.Expires == true ? Time(entry.Times.Expiry) : "",
            ]
        );

    private static string Version(KdbxEntry entry, bool hasHistory) =>
        $"{Time(entry.Times?.Modified)} {Content(entry)}"
        + (
            hasHistory
                ? $" <{string.Join("> <", (entry.History?.Items ?? []).Select(each => Version(each, true)))}>"
                : ""
        );

    private static IEnumerable<string> Data(string owner, KdbxList<KdbxCustomData>? data) =>
        (data?.Items ?? [])
            .OrderBy(item => item.Key, StringComparer.Ordinal)
            .Select(item => $"data {owner} {item.Key}={item.Value.Text()}");

    private static string Tags(string? tags) =>
        string.Join(
            ";",
            (tags ?? "").Split([';', ','], StringSplitOptions.RemoveEmptyEntries).Distinct().Order()
        );

    private static string Time(DateTime? time) =>
        time?.ToString("s", CultureInfo.InvariantCulture) ?? "-";
}
