using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>An entry of the result.</summary>
/// <param name="Node">The entry; it can be the object of the open database.</param>
/// <param name="Winner">The version whose content it has.</param>
/// <param name="Parts">What differed, or nothing.</param>
/// <param name="Loser">What becomes of the other content.</param>
/// <param name="ChangesOpen">Whether the open database gets another content or history.</param>
/// <param name="Dropped">How many versions of the two histories the result does not have.</param>
internal readonly record struct EntryResult(
    KdbxEntry Node,
    MergeSide Winner,
    MergeParts Parts,
    MergeLoser Loser,
    bool ChangesOpen,
    int Dropped
);

/// <summary>
/// Merges two versions of an entry. The one that was changed last is taken as a whole, and the other one goes
/// into the history.
/// </summary>
/// <param name="digest">Compares contents.</param>
/// <param name="limits">Has the limits of the history that the result has.</param>
internal sealed class EntryMerger(ContentDigest digest, KdbxMeta limits)
{
    private readonly HistoryMerger _history = new(digest, limits);

    /// <summary>Merges the two, but for their place.</summary>
    internal EntryResult Merge(KdbxEntry open, KdbxEntry other)
    {
        var (own, second) = (Present(open), Present(other));
        var (ownHistory, otherHistory) = (History(open), History(other));
        var isSame = own.Mark.Known == second.Mark.Known && own.Mark.Unknown == second.Mark.Unknown;
        var side = isSame
            ? Side(MergeTime.Compare(own.Mark.Modified, second.Mark.Modified) >= 0)
            : Winner(own, second, ownHistory, otherHistory);
        var (winner, loser) = side == MergeSide.Open ? (own, second) : (second, own);
        var (kept, lost) =
            side == MergeSide.Open ? (ownHistory, otherHistory) : (otherHistory, ownHistory);

        var losesNothing = isSame || winner.Mark.Covers(loser.Mark);
        var (history, dropped) = _history.Join(winner, losesNothing ? null : loser, kept, lost);
        var changesHistory = !AreSame(ownHistory, history);
        var (ownMarks, otherMarks) = ProtectionMarks.Differences(open, other);
        var isWhole = side == MergeSide.Open && !changesHistory;
        var node = isWhole ? open : Build(winner.Entry, other, history);
        var unknown = UnknownMerger.Join(digest, ref node, open, other, side);
        // The same content keeps a mark that one of the two has.
        var joinsMarks = isSame && (ownMarks || otherMarks);
        node = joinsMarks ? ProtectionMarks.Join(node, open, other) : node;

        var parts =
            !isSame ? digest.Differences(open, other)
            : changesHistory || !AreSame(otherHistory, history) ? MergeParts.History
            : own.Mark == second.Mark ? MergeParts.None
            : MergeParts.Time;
        parts |= unknown.IsNone ? MergeParts.None : MergeParts.OtherData;
        parts |= ownMarks || otherMarks ? MergeParts.Protection : MergeParts.None;
        return new(
            node,
            side,
            parts,
            unknown.IsLost || (!losesNothing && !Holds(history, loser.Mark)) ? MergeLoser.Lost
                : losesNothing ? MergeLoser.None
                : Holds(kept, loser.Mark) ? MergeLoser.InHistory
                : MergeLoser.ToHistory,
            side == MergeSide.Other
                || changesHistory
                || unknown.ChangesOpen
                || (joinsMarks && ownMarks),
            dropped
        );
    }

    /// <summary>
    /// The version that was changed last. That the history of one holds the other shows it even when a clock was
    /// wrong; otherwise the times tell. For equal ones the content decides, so that both ways to merge
    /// give the same.
    /// </summary>
    private MergeSide Winner(
        MarkedVersion open,
        MarkedVersion other,
        List<MarkedVersion> openHistory,
        List<MarkedVersion> otherHistory
    )
    {
        var isAfter = Holds(openHistory, other.Mark);
        if (isAfter != Holds(otherHistory, open.Mark))
        {
            return Side(isAfter);
        }
        var order = MergeTime.Compare(open.Mark.Modified, other.Mark.Modified);
        if (order != 0)
        {
            return Side(order > 0);
        }
        // Another program dropped what it does not know when it saved.
        var hasMore = open.Mark.Covers(other.Mark);
        return Side(
            hasMore != other.Mark.Covers(open.Mark)
                ? hasMore
                : digest.Compare(open.Entry, other.Entry) > 0
        );
    }

    /// <summary>Makes the entry, which shares no object with the other version.</summary>
    private static KdbxEntry Build(KdbxEntry winner, KdbxEntry other, List<MarkedVersion> history)
    {
        var node = new KdbxEntry();
        ModelCopy.Copy(winner, node);
        if (winner.History is null && history.Count == 0)
        {
            return node;
        }
        node.History = new KdbxList<KdbxEntry>();
        HashSet<KdbxEntry> foreign = [.. other.History?.ItemList ?? []];
        node.History.ItemList.AddRange(
            history.Select(version =>
                foreign.Contains(version.Entry)
                    ? DatabaseSnapshot.Entry(version.Entry)
                    : version.Entry
            )
        );
        return node;
    }

    private MarkedVersion Present(KdbxEntry entry) =>
        new(entry, digest.Version(entry, hasHistory: false));

    private List<MarkedVersion> History(KdbxEntry entry) =>
        [
            .. (entry.History?.ItemList ?? []).Select(version => new MarkedVersion(
                version,
                digest.Version(version, hasHistory: true)
            )),
        ];

    private static bool Holds(List<MarkedVersion> history, VersionMark mark) =>
        history.Exists(version =>
            version.Mark.Modified == mark.Modified && version.Mark.Covers(mark)
        );

    private static bool AreSame(List<MarkedVersion> one, List<MarkedVersion> other) =>
        one.Select(version => version.Mark).SequenceEqual(other.Select(version => version.Mark));

    private static MergeSide Side(bool isOpen) => isOpen ? MergeSide.Open : MergeSide.Other;
}
