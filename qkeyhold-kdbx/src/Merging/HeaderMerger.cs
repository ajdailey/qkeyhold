using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>
/// Merges what stands around the groups: data of other programs in both headers, what this program does not
/// know, and the notes of deletions. Cipher, compression and key derivation are named only: they go with the key.
/// </summary>
/// <param name="open">The open database.</param>
/// <param name="other">The other version.</param>
/// <param name="meta">Gets the differences.</param>
/// <param name="digest">Compares contents.</param>
internal sealed class HeaderMerger(
    SideIndex open,
    SideIndex other,
    MetaMerger meta,
    ContentDigest digest
)
{
    /// <summary>The version with the newer settings; for equal ones that of the open database.</summary>
    private readonly MergeSide _newer =
        MergeTime.Compare(open.Database.Meta.SettingsChanged, other.Database.Meta.SettingsChanged)
        >= 0
            ? MergeSide.Open
            : MergeSide.Other;

    /// <summary>Merges the unencrypted header.</summary>
    internal KdbxHeader Header()
    {
        var (own, others) = (open.Database.FileHeader, other.Database.FileHeader);
        var (ownKey, otherKey) = (open.Database.Header, other.Database.Header);
        if (Encryption(ownKey) != Encryption(otherKey))
        {
            meta.Differences.Add(
                new MergeSetting
                {
                    Kind = MergeSettingKind.Encryption,
                    Source = MergeSide.Open,
                    ChangesDatabase = true,
                    IsLost = true,
                    Headers = (ownKey, otherKey),
                }
            );
        }
        var items = Union(
            own.PublicCustomData?.Items ?? [],
            others.PublicCustomData?.Items ?? [],
            item => item.Name,
            (one, two) => one.Type == two.Type && one.Value.Span.SequenceEqual(two.Value.Span),
            (item, source, effect) =>
                meta.Add(MergeSettingKind.PublicData, source, effect, item.Name)
        );
        var fields = Union(
            own.UnknownFields,
            others.UnknownFields,
            field => field.Id,
            (one, two) => one.Value.Span.SequenceEqual(two.Value.Span),
            AddUnknown
        );
        return new KdbxHeader
        {
            Summary = own.Summary,
            PublicCustomData =
                own.PublicCustomData is null && others.PublicCustomData is null
                    ? null
                    : new VariantItems(items),
            UnknownFields = fields,
        };
    }

    private static (DatabaseCipher, bool, KeyDerivationCost) Encryption(DatabaseHeader header) =>
        (header.Cipher, header.IsCompressed, header.KeyDerivation);

    /// <summary>Merges the unknown fields of the encrypted header.</summary>
    internal IReadOnlyList<UnknownInnerField> InnerFields() =>
        Union(
            open.Database.UnknownInnerFields,
            other.Database.UnknownInnerFields,
            field => field.Id,
            (one, two) => digest.Value(one.Value) == digest.Value(two.Value),
            AddUnknown
        );

    /// <summary>Merges the unknown elements beside the root group and in the document.</summary>
    /// <param name="document">The result.</param>
    internal void Unknown(KdbxDatabase document)
    {
        var (own, others) = (open.Database, other.Database);
        var effect =
            UnknownMerger.Merge(digest, document, own, others, _newer)
            | UnknownMerger.Merge(digest, document.Root, own.Root, others.Root, _newer);
        if (document.Root.DeletedObjects is { } notes)
        {
            effect |= UnknownMerger.Merge(
                digest,
                notes,
                own.Root.DeletedObjects,
                others.Root.DeletedObjects,
                _newer
            );
        }
        if (!effect.IsNone)
        {
            meta.Add(MergeSettingKind.UnknownContent, _newer, effect);
        }
    }

    /// <summary>
    /// Joins the notes of both, each UUID once with its latest time. A note of something the result has goes,
    /// or the next merge would delete it.
    /// </summary>
    /// <param name="isAlive">Tells whether the result has something with a UUID and deleted nothing with it.</param>
    /// <param name="isNamed">Tells whether the plan names the deletion as one of a version.</param>
    /// <param name="most">The most notes; the oldest go.</param>
    internal KdbxList<KdbxDeletedObject>? Notes(
        Func<Guid, bool> isAlive,
        Func<Guid, bool> isNamed,
        int most
    )
    {
        var (own, others) = (open.Database.Root.DeletedObjects, other.Database.Root.DeletedObjects);
        if (own is null && others is null)
        {
            return null;
        }
        Dictionary<Guid, KdbxDeletedObject> latest = new(open.Ids);
        var result = new KdbxList<KdbxDeletedObject>();
        // One without a UUID says nothing, and only the open database keeps its own.
        result.ItemList.AddRange(
            (own?.ItemList ?? []).Until(digest.Cancel).Where(note => note.Id is null).Select(Copy)
        );
        foreach (
            var note in (own?.ItemList ?? []).Concat(others?.ItemList ?? []).Until(digest.Cancel)
        )
        {
            if (note.Id is not { } id)
            {
                continue;
            }
            if (!latest.TryGetValue(id, out var known))
            {
                if (!isAlive(id))
                {
                    latest.Add(id, Copy(note));
                    result.ItemList.Add(latest[id]);
                }
            }
            else if (MergeTime.Compare(note.DeletionTime, known.DeletionTime) > 0)
            {
                known.DeletionTime = note.DeletionTime;
            }
        }
        var effect = new MergeEffect(
            latest.Until(digest.Cancel).Any(each => IsNews(open, each.Key, each.Value)),
            latest.Until(digest.Cancel).Any(each => IsNews(other, each.Key, each.Value)),
            false
        );
        if (!effect.IsNone)
        {
            meta.Add(
                MergeSettingKind.DeletionNotes,
                effect.ChangesOpen ? MergeSide.Other : MergeSide.Open,
                effect
            );
        }
        if (result.ItemList.Count > most)
        {
            var dropped = DeletionLog.Oldest(result.ItemList, result.ItemList.Count - most);
            result.ItemList.RemoveAll(dropped.Contains);
        }
        return result;

        bool IsNews(SideIndex side, Guid id, KdbxDeletedObject note) =>
            !isNamed(id)
            && (!side.HasNote(id) || MergeTime.Compare(note.DeletionTime, side.DeletedAt(id)) > 0);
    }

    private static KdbxDeletedObject Copy(KdbxDeletedObject note)
    {
        var copy = new KdbxDeletedObject { Id = note.Id, DeletionTime = note.DeletionTime };
        copy.ShareUnknown(note);
        return copy;
    }

    private void AddUnknown<T>(T field, MergeSide source, MergeEffect effect) =>
        meta.Add(MergeSettingKind.UnknownContent, source, effect);

    /// <summary>Joins two lists by name; of two with the same name that of the newer version wins.</summary>
    private List<T> Union<T, TName>(
        IReadOnlyList<T> own,
        IReadOnlyList<T> others,
        Func<T, TName> name,
        Func<T, T, bool> isSameItem,
        Action<T, MergeSide, MergeEffect> add
    )
        where TName : notnull
    {
        // A name can be there more than once: those with the same name belong together only as a whole.
        var (first, second) = (
            own.Until(digest.Cancel).ToLookup(name),
            others.Until(digest.Cancel).ToLookup(name)
        );
        List<T> result = [];
        foreach (var mine in first.Until(digest.Cancel))
        {
            var theirs = second[mine.Key].ToList();
            var isSame =
                mine.Count() == theirs.Count
                && mine.Zip(theirs).All(pair => isSameItem(pair.First, pair.Second));
            var takesTheirs = !isSame && theirs.Count > 0 && _newer == MergeSide.Other;
            if (!isSame)
            {
                add(
                    mine.First(),
                    takesTheirs ? MergeSide.Other : MergeSide.Open,
                    new(takesTheirs, !takesTheirs, theirs.Count > 0)
                );
            }
            result.AddRange(takesTheirs ? theirs : mine);
        }
        foreach (var each in others.Until(digest.Cancel).Where(each => !first.Contains(name(each))))
        {
            add(each, MergeSide.Other, new(true, false, false));
            result.Add(each);
        }
        return result;
    }
}
