using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>Merges the histories of two versions of an entry within the limits of the result.</summary>
/// <param name="digest">Compares contents.</param>
/// <param name="limits">Has the limits.</param>
internal sealed class HistoryMerger(ContentDigest digest, KdbxMeta limits)
{
    /// <summary>The most versions.</summary>
    private readonly long _mostItems = limits.HistoryMaxItems is { } items and >= 0
        ? items
        : long.MaxValue;

    /// <summary>The most bytes of all versions together.</summary>
    private readonly long _mostBytes = limits.HistoryMaxSize is { } size and >= 0
        ? size
        : long.MaxValue;

    private bool KeepsNone => _mostItems == 0 || _mostBytes == 0;

    /// <summary>Joins the histories.</summary>
    /// <param name="winner">The version the result shows.</param>
    /// <param name="loser">The other one, or null when nothing is lost with it.</param>
    /// <param name="kept">The history of the winner.</param>
    /// <param name="lost">That of the loser.</param>
    /// <returns>
    /// The history, and how many versions of the two it does not have. Some of them the winner can have dropped
    /// before; the files do not tell which, as an earlier merge can have put an old version into one of them.
    /// </returns>
    internal (List<MarkedVersion> History, int Dropped) Join(
        MarkedVersion winner,
        MarkedVersion? loser,
        List<MarkedVersion> kept,
        List<MarkedVersion> lost
    )
    {
        var known = Marks(kept);
        List<MarkedVersion> added =
        [
            .. lost.Until(digest.Cancel)
                .Where(version => version.Mark != winner.Mark && known.Add(version.Mark)),
        ];
        if (loser is { } present && known.Add(present.Mark))
        {
            // A version has none of its own, and one would count for the size.
            var version = new KdbxEntry();
            ModelCopy.Copy(present.Entry, version);
            added.Add(present with { Entry = version });
        }
        // One that has all of the other stays as it is, also above a limit, and is cut by the next change: devices
        // that only merge would cut it and bring it back in turn. A limit of 0 keeps none in the end.
        var others = Marks(lost);
        var hasNoMore = loser is null && kept.TrueForAll(version => others.Contains(version.Mark));
        if (added.Count == 0 && (hasNoMore || loser is not null || !KeepsNone))
        {
            return (kept, 0);
        }
        if (hasNoMore && !KeepsNone)
        {
            return (lost, 0);
        }
        return Cut(Sorted(kept, added), winner.Mark, loser?.Mark);
    }

    /// <summary>
    /// Drops the oldest versions above a limit. Only the version that lost in this merge stays above it, and
    /// one larger than the size limit takes no room from the others. A limit of 0 keeps none.
    /// </summary>
    private (List<MarkedVersion> History, int Dropped) Cut(
        List<MarkedVersion> versions,
        VersionMark winner,
        VersionMark? loser
    )
    {
        if (KeepsNone)
        {
            return ([], versions.Count(version => version.Mark != winner));
        }
        var (items, bytes) = (_mostItems, _mostBytes);
        var stays = new bool[versions.Count];
        var free = loser is { } mark ? versions.FindIndex(version => version.Mark == mark) : -1;
        if (free >= 0)
        {
            var size = ModelCopy.Size(versions[free].Entry);
            stays[free] = true;
            items--;
            bytes -= size <= _mostBytes ? size : 0;
        }
        // The newest first, and last of all a copy of the present version, which takes no room from others.
        foreach (
            var i in Enumerable
                .Range(0, versions.Count)
                .Reverse()
                .OrderBy(i => versions[i].Mark == winner)
        )
        {
            digest.Cancel.ThrowIfCancellationRequested();
            var size = ModelCopy.Size(versions[i].Entry);
            if (!stays[i] && items > 0 && size <= bytes)
            {
                // One without room goes, and older ones that have it stay: they would come back with the next
                // merge.
                stays[i] = true;
                items--;
                bytes -= size;
            }
        }
        // A client can have written the present version into the history too. That one is not gone.
        return (
            [.. versions.Where((_, i) => stays[i])],
            versions.Where((version, i) => !stays[i] && version.Mark != winner).Count()
        );
    }

    /// <summary>
    /// Joins two histories by time. Versions of the same second keep their order when they all come from one
    /// history, and get one that depends on their contents alone otherwise.
    /// </summary>
    private List<MarkedVersion> Sorted(List<MarkedVersion> kept, List<MarkedVersion> added)
    {
        List<MarkedVersion> result = [];
        var own = Marks(kept);
        var both = kept.DistinctBy(version => version.Mark).Concat(added);
        // Not by a table of the times: whoever made the file chose them, and their hash codes with them.
        List<MarkedVersion> second = [];
        foreach (var version in both.OrderBy(version => version.Mark.Modified).Until(digest.Cancel))
        {
            if (second.Count > 0 && second[0].Mark.Modified != version.Mark.Modified)
            {
                AddSecond();
            }
            second.Add(version);
        }
        AddSecond();
        return result;

        void AddSecond()
        {
            result.AddRange(
                second.Exists(each => own.Contains(each.Mark))
                && second.Exists(each => !own.Contains(each.Mark))
                    ? digest.Order(second)
                    : second
            );
            second.Clear();
        }
    }

    private HashSet<VersionMark> Marks(List<MarkedVersion> versions) =>
        [.. versions.Until(digest.Cancel).Select(version => version.Mark)];
}
