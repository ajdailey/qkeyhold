using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>Makes one plan: the whole content of the result, and what is not the same in both versions.</summary>
/// <param name="database">The open database.</param>
/// <param name="second">The other version.</param>
/// <param name="limits">The limits of the result.</param>
/// <param name="cancel">Ends the work.</param>
internal sealed class MergePlanner(
    KdbxDatabase database,
    KdbxDatabase second,
    KdbxLimits limits,
    CancellationToken cancel
)
{
    /// <summary>The most passes that look for icons nothing needs any more.</summary>
    private const int MostPasses = 8;

    /// <summary>The digests that were made, for tests: a bound on the work that no clock changes.</summary>
    internal long Digests { get; private set; }

    /// <summary>Compares the UUIDs of this plan.</summary>
    internal IdComparer Ids { get; } = new();

    /// <summary>Gets the number of each digest before it is made, for tests.</summary>
    internal Action<long>? BeforeDigest { get; set; }

    /// <summary>Makes the plan.</summary>
    /// <returns>Null while an edit runs.</returns>
    /// <exception cref="MergeRefusedException">There is none.</exception>
    /// <exception cref="KdbxException">The result is beyond a limit.</exception>
    internal MergePlan? Run()
    {
        cancel.ThrowIfCancellationRequested();
        using var use = second.Use();
        ObjectDisposedException.ThrowIf(second.IsClosed, second);
        // Nothing is added to it. The dispose of a copy clears this and not the values, which it shares.
        using var none = new SecretPool(new Budget(new KdbxLimits(), CancellationToken.None));
        // From here on edits go on.
        using var copy = database.Copy(none);
        if (copy is null)
        {
            return null;
        }
        ObjectDisposedException.ThrowIf(database.IsClosed, database);
        var rootId = copy.Root.Group.Id!.Value;
        var open = new SideIndex(copy, rootId, Ids, cancel);
        var other = new SideIndex(second, rootId, Ids, cancel);
        var hasOtherRoot = second.Root.Group.Id != rootId;
        if (hasOtherRoot && open.Groups.ContainsKey(second.Root.Group.Id!.Value))
        {
            throw new MergeRefusedException(MergeRefusal.RootMoved);
        }

        var moves = new LastMoves(open, other, cancel);
        using var digest = new ContentDigest(cancel) { Before = BeforeDigest };
        HashSet<Guid> unused = new(Ids);
        for (var pass = 1; ; pass++)
        {
            var meta = new MetaMerger(open, other, digest);
            var icons = new IconMerger(open, other, meta, digest, unused);
            digest.DeadIcons = icons.Merge();
            var places = new PlaceMerger(
                open,
                other,
                meta.BinSide,
                moves,
                new ActionTimes(digest, moves),
                limits.Depth,
                cancel
            );
            var tree = places.Merge();
            var items = new ItemList(open, other, moves);
            var groups = new TreeMerger(open, moves, digest, meta.Result, items, cancel);
            var root = groups.Merge(tree);
            // An icon can go only after the entries were merged, and is part of their content.
            var count = unused.Count;
            unused.UnionWith(icons.Unused(root));
            // Each icon that goes can end the need for another one. What such a chain leaves stays.
            if (unused.Count == count || pass == MostPasses)
            {
                Digests = digest.Count;
                meta.NameGroups(places);
#pragma warning disable CA2000 // It has nothing of its own to clear.
                var merged = Join(open, other, (meta, groups, digest), root, none);
#pragma warning restore CA2000
                return Check(copy, merged, items.Items, meta, hasOtherRoot);
            }
        }
    }

    /// <summary>Puts the parts of the result together.</summary>
    private KdbxDatabase Join(
        SideIndex open,
        SideIndex other,
        (MetaMerger Meta, TreeMerger Groups, ContentDigest Digest) from,
        KdbxGroup root,
        SecretPool none
    )
    {
        var (meta, groups, digest) = from;
        var (copy, dead) = (open.Database, digest.DeadIcons);
        var header = new HeaderMerger(open, other, meta, digest);
#pragma warning disable CA2000 // It has nothing of its own to clear.
        var merged = new KdbxDatabase(database.Pool, none, copy.Revision)
        {
            FileHeader = header.Header(),
            InnerCipher = copy.InnerCipher,
            UnknownInnerFields = header.InnerFields(),
            Attachments = copy.Attachments,
            ReadOnlyReasons = [],
            Meta = meta.Result,
            Root = new KdbxRoot
            {
                Group = root,
                DeletedObjects = header.Notes(
                    id => groups.IsAlive(id) || meta.HasIcon(id),
                    id => groups.IsDeleted(id) || dead.Contains(id),
                    limits.Objects
                ),
            },
        };
#pragma warning restore CA2000
        merged.MarkSaved(MergePlan.Header(copy.Header, second.Header, MergeSide.Open));
        header.Unknown(merged);
        ClearIcons(merged, dead);
        ShareAttachments(copy, merged, digest);
        return merged;
    }

    private MergePlan Check(
        KdbxDatabase copy,
        KdbxDatabase merged,
        List<MergeItem> items,
        MetaMerger meta,
        bool hasOtherRoot
    )
    {
        SizeCheck.Run(merged, limits, cancel);
        // The objects of the open database go, its replaced values stay until it is closed.
        var objects = Math.Max(0, ModelMemory.Of(merged, cancel) - ModelMemory.Of(copy, cancel));
        var budget = new Budget(
            limits with
            {
                RetainedBytes = database.Pool.Budget.Retained,
            },
            cancel
        );
        budget.Retain(objects);
        new ModelImport(merged, database.Pool).Count(budget);

        var keyChanged = second.Meta.MasterKeyChanged;
        return new MergePlan(database, second, merged, objects)
        {
            Items = items,
            Settings = meta.Differences,
            HasOtherRoot = hasOtherRoot,
            OtherKeyChanged =
                MergeTime.Compare(keyChanged, copy.Meta.MasterKeyChanged) > 0
                    ? MergeTime.Seconds(keyChanged)
                    : null,
        };
    }

    /// <summary>Takes the icons that one version deleted from everything that shows them, as an edit does.</summary>
    private void ClearIcons(KdbxDatabase merged, IReadOnlySet<Guid> dead)
    {
        if (dead.Count == 0)
        {
            return;
        }
        foreach (var group in merged.Root.Group.WithGroups().Until(cancel))
        {
            group.CustomIcon = Alive(group.CustomIcon);
        }
        foreach (var version in merged.Root.Group.AllVersions().Until(cancel))
        {
            version.CustomIcon = Alive(version.CustomIcon);
        }

        Guid? Alive(Guid? icon) => icon is { } id && dead.Contains(id) ? null : icon;
    }

    /// <summary>
    /// Has attachments of the other version use the same content of the open database, so that a save does
    /// not write it twice.
    /// </summary>
    private void ShareAttachments(KdbxDatabase copy, KdbxDatabase merged, ContentDigest digest)
    {
        KdbxAttachment[] foreign =
        [
            .. merged
                .Root.Group.AllVersions()
                .Until(cancel)
                .SelectMany(version => version.AttachmentList)
                .Where(attachment => attachment.Content?.IsOf(database.Pool) == false),
        ];
        if (foreign.Length == 0)
        {
            return;
        }
        Dictionary<(ContentMark, bool), SecretValue> known = [];
        foreach (var version in copy.Root.Group.AllVersions())
        {
            foreach (var content in version.AttachmentList.Select(each => each.Content))
            {
                cancel.ThrowIfCancellationRequested();
                if (content is not null)
                {
                    known.TryAdd((digest.Attachment(content), content.IsProtected), content);
                }
            }
        }
        foreach (var attachment in foreign)
        {
            cancel.ThrowIfCancellationRequested();
            var content = attachment.Content!;
            // The number belongs to the file of the other version.
            attachment.Reference = null;
            attachment.Content = known.GetValueOrDefault(
                (digest.Attachment(content), content.IsProtected),
                content
            );
        }
    }
}
