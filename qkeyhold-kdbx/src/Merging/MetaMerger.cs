using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>
/// Merges the settings and the shared data. A setting with a time of its own counts by that, the others by
/// the time of the last change of any setting. What concerns the master key stays as in the open database.
/// </summary>
internal sealed class MetaMerger
{
    private readonly SideIndex _open;
    private readonly SideIndex _other;

    /// <summary>The version with the newer settings, or null when nobody can tell.</summary>
    private readonly MergeSide? _newer;

    private HashSet<Guid> _icons;

    /// <summary>Merges everything but the groups that settings name.</summary>
    /// <param name="open">The open database.</param>
    /// <param name="other">The other version.</param>
    /// <param name="digest">Compares contents.</param>
    internal MetaMerger(SideIndex open, SideIndex other, ContentDigest digest)
    {
        (_open, _other, _icons) = (open, other, new(open.Ids));
        var (own, others) = (open.Database.Meta, other.Database.Meta);
        Result = DatabaseSnapshot.Meta(own);
        _newer = MergeTime.Compare(open.SettingsChanged, other.SettingsChanged) switch
        {
            > 0 => MergeSide.Open,
            < 0 => MergeSide.Other,
            _ => null,
        };
        MergeTexts(own, others);
        MergeSettings(own, others);
        MergeData(own, others, digest);
        BinSide = ChooseGroup(
            (own.RecycleBinChanged, open.Bin?.Id, own.RecycleBinEnabled != false),
            (others.RecycleBinChanged, other.Bin?.Id, others.RecycleBinEnabled != false)
        );
    }

    /// <summary>The settings of the result.</summary>
    internal KdbxMeta Result { get; }

    /// <summary>What is not the same in both.</summary>
    internal List<MergeSetting> Differences { get; } = [];

    /// <summary>The version whose recycle bin the result has.</summary>
    internal MergeSide BinSide { get; }

    /// <summary>Whether the result has a custom icon with a UUID.</summary>
    internal bool HasIcon(Guid id) => _icons.Contains(id);

    /// <summary>Sets the custom icons.</summary>
    internal void SetIcons(KdbxList<KdbxIcon> icons)
    {
        Result.CustomIcons = icons;
        _icons = icons.ItemList.Select(icon => icon.Id).OfType<Guid>().ToHashSet(_open.Ids);
    }

    /// <summary>Sets the groups that settings name, once it is known which groups the result has.</summary>
    internal void NameGroups(PlaceMerger places)
    {
        var (own, others) = (_open.Database.Meta, _other.Database.Meta);
        Result.RecycleBinChanged = MergeTime.Latest(
            own.RecycleBinChanged,
            others.RecycleBinChanged
        );
        Result.RecycleBinEnabled =
            BinSide == MergeSide.Open ? own.RecycleBinEnabled : others.RecycleBinEnabled;
        Result.RecycleBin = Alive(
            places,
            BinSide,
            _open.Bin?.Id,
            _other.Bin?.Id,
            own.RecycleBin ?? others.RecycleBin
        );
        AddGroup(
            places,
            MergeSettingKind.RecycleBin,
            (Result.RecycleBin, Result.RecycleBinEnabled != false),
            (_open.Bin?.Id, own.RecycleBinEnabled != false),
            (_other.Bin?.Id, others.RecycleBinEnabled != false)
        );

        var (first, second) = (
            Existing(_open, own.EntryTemplatesGroup),
            Existing(_other, others.EntryTemplatesGroup)
        );
        var side = ChooseGroup(
            (own.EntryTemplatesGroupChanged, first, true),
            (others.EntryTemplatesGroupChanged, second, true)
        );
        Result.EntryTemplatesGroupChanged = MergeTime.Latest(
            own.EntryTemplatesGroupChanged,
            others.EntryTemplatesGroupChanged
        );
        Result.EntryTemplatesGroup = Alive(
            places,
            side,
            first,
            second,
            own.EntryTemplatesGroup ?? others.EntryTemplatesGroup
        );
        AddGroup(
            places,
            MergeSettingKind.TemplatesGroup,
            (Result.EntryTemplatesGroup, true),
            (first, true),
            (second, true)
        );
    }

    /// <summary>The names of the database and of new entries, which have times of their own.</summary>
    private void MergeTexts(KdbxMeta own, KdbxMeta others)
    {
        (Result.DatabaseName, Result.DatabaseNameChanged) = Text(
            MergeSettingKind.Name,
            (own.DatabaseName, own.DatabaseNameChanged),
            (others.DatabaseName, others.DatabaseNameChanged)
        );
        (Result.DatabaseDescription, Result.DatabaseDescriptionChanged) = Text(
            MergeSettingKind.Description,
            (own.DatabaseDescription, own.DatabaseDescriptionChanged),
            (others.DatabaseDescription, others.DatabaseDescriptionChanged)
        );
        (Result.DefaultUserName, Result.DefaultUserNameChanged) = Text(
            MergeSettingKind.DefaultUserName,
            (own.DefaultUserName, own.DefaultUserNameChanged),
            (others.DefaultUserName, others.DefaultUserNameChanged)
        );
    }

    private void MergeSettings(KdbxMeta own, KdbxMeta others)
    {
        Result.SettingsChanged = MergeTime.Latest(_open.SettingsChanged, _other.SettingsChanged)
            ?? FirstSweep();
        var (color, _) = Text(
            MergeSettingKind.Color,
            (own.Color?.ToUpperInvariant(), _open.SettingsChanged),
            (others.Color?.ToUpperInvariant(), _other.SettingsChanged)
        );
        Result.Color = color == own.Color?.ToUpperInvariant() ? own.Color : others.Color;

        (Result.HistoryMaxItems, Result.HistoryMaxSize) = Pick(
            MergeSettingKind.HistoryLimits,
            (own.HistoryMaxItems, own.HistoryMaxSize),
            (others.HistoryMaxItems, others.HistoryMaxSize),
            limits => (Unlimited(limits.HistoryMaxItems), Unlimited(limits.HistoryMaxSize)),
            // Of equally new ones that which keeps more.
            (one, two) =>
                (
                    Highest(one.HistoryMaxItems, two.HistoryMaxItems),
                    Highest(one.HistoryMaxSize, two.HistoryMaxSize)
                ),
            result =>
                (
                    Limits(own.HistoryMaxItems, own.HistoryMaxSize),
                    Limits(others.HistoryMaxItems, others.HistoryMaxSize),
                    Limits(result.HistoryMaxItems, result.HistoryMaxSize)
                )
        );
        Result.MaintenanceHistoryDays = Pick(
            MergeSettingKind.MaintenanceDays,
            own.MaintenanceHistoryDays,
            others.MaintenanceHistoryDays,
            days => days,
            (one, two) => one > two ? one : two
        );
        (Result.MasterKeyChangeRec, Result.MasterKeyChangeForce, Result.MasterKeyChangeForceOnce) =
            Pick(
                MergeSettingKind.KeyChangeAdvice,
                (own.MasterKeyChangeRec, own.MasterKeyChangeForce, own.MasterKeyChangeForceOnce),
                (
                    others.MasterKeyChangeRec,
                    others.MasterKeyChangeForce,
                    others.MasterKeyChangeForceOnce
                ),
                advice =>
                    (
                        advice.MasterKeyChangeRec ?? -1,
                        advice.MasterKeyChangeForce ?? -1,
                        advice.MasterKeyChangeForceOnce == true
                    ),
                (one, two) =>
                    (
                        Highest(one.MasterKeyChangeRec, two.MasterKeyChangeRec),
                        Highest(one.MasterKeyChangeForce, two.MasterKeyChangeForce),
                        one.MasterKeyChangeForceOnce == true || two.MasterKeyChangeForceOnce == true
                    )
            );
        Result.MemoryProtection = Protection(own.MemoryProtection, others.MemoryProtection);
    }

    /// <summary>
    /// With both swept, the first time: as for the moves, the result is a version swept then. Without a time,
    /// KeePass and KeePassXC would write that of their next opening, which would look like a change. If only one
    /// was swept and the other has no time, neither has the result.
    /// </summary>
    private DateTime? FirstSweep()
    {
        var (own, others) = (
            _open.Database.Meta.SettingsChanged,
            _other.Database.Meta.SettingsChanged
        );
        return MergeTime.Compare(own, others) <= 0 ? own : others;
    }

    private KdbxMemoryProtection? Protection(
        KdbxMemoryProtection? own,
        KdbxMemoryProtection? others
    )
    {
        var protection = Pick(
            MergeSettingKind.MemoryProtection,
            Flags(own),
            Flags(others),
            flags => flags,
            (one, two) =>
                (
                    one.Title || two.Title,
                    one.UserName || two.UserName,
                    one.Password || two.Password,
                    one.Url || two.Url,
                    one.Notes || two.Notes
                )
        );
        if (own is null && others is null)
        {
            return null;
        }
        var result = new KdbxMemoryProtection
        {
            Title = protection.Title,
            UserName = protection.UserName,
            Password = protection.Password,
            Url = protection.Url,
            Notes = protection.Notes,
        };
        return result;

        // What a client protects when the file does not say.
        static (bool Title, bool UserName, bool Password, bool Url, bool Notes) Flags(
            KdbxMemoryProtection? from
        ) =>
            (
                from?.Title == true,
                from?.UserName == true,
                from?.Password != false,
                from?.Url == true,
                from?.Notes == true
            );
    }

    private void MergeData(KdbxMeta own, KdbxMeta others, ContentDigest digest)
    {
        List<DataDifference> data = [];
        Result.CustomData = new DataMerger(digest).Merge(
            own.CustomData,
            others.CustomData,
            _newer,
            data
        );
        foreach (var (key, source, effect) in data)
        {
            Add(MergeSettingKind.CustomData, source, effect, key);
        }
        var unknown = UnknownMerger.Merge(digest, Result, own, others, _newer);
        if (Result.MemoryProtection is { } protection)
        {
            unknown |= UnknownMerger.Merge(
                digest,
                protection,
                own.MemoryProtection,
                others.MemoryProtection,
                _newer
            );
        }
        if (!unknown.IsNone)
        {
            Add(MergeSettingKind.UnknownContent, _newer ?? MergeSide.Open, unknown);
        }
    }

    /// <summary>Adds a difference.</summary>
    internal void Add(
        MergeSettingKind kind,
        MergeSide source,
        MergeEffect effect,
        string? name = null,
        (HistoryLimits, HistoryLimits, HistoryLimits)? limits = null
    ) =>
        Differences.Add(
            new MergeSetting
            {
                Kind = kind,
                Source = source,
                ChangesDatabase = effect.ChangesOpen || effect.IsLost,
                IsLost = effect.IsLost,
                ItemName = name,
                Limits = limits,
            }
        );

    /// <summary>Takes the newer of two texts, else one that is not empty, else the later in the alphabet.</summary>
    private (string? Text, DateTime? Changed) Text(
        MergeSettingKind kind,
        (string? Text, DateTime? Changed) own,
        (string? Text, DateTime? Changed) others
    )
    {
        var order = MergeTime.Compare(own.Changed, others.Changed);
        if ((own.Text ?? "") == (others.Text ?? ""))
        {
            return (own.Text, MergeTime.Latest(own.Changed, others.Changed));
        }
        var isOpen = order > 0 || (order == 0 && string.CompareOrdinal(own.Text, others.Text) > 0);
        var isLost = !string.IsNullOrEmpty(isOpen ? others.Text : own.Text);
        Differences.Add(
            new MergeSetting
            {
                Kind = kind,
                Source = isOpen ? MergeSide.Open : MergeSide.Other,
                ChangesDatabase = !isOpen || isLost,
                IsLost = isLost,
                OpenValue = own.Text,
                OtherValue = others.Text,
                NewValue = isOpen ? own.Text : others.Text,
            }
        );
        return isOpen ? own : others;
    }

    /// <summary>Takes the value of the version with the newer settings.</summary>
    /// <param name="kind">What it is about.</param>
    /// <param name="own">The value in the open database.</param>
    /// <param name="others">That in the other version.</param>
    /// <param name="meaning">What a client makes of a value; two with the same meaning are the same.</param>
    /// <param name="join">Makes one value of both when nobody can tell which is newer.</param>
    /// <param name="show">Gives the limits of the history for the plan, or is null.</param>
    private T Pick<T, TMeaning>(
        MergeSettingKind kind,
        T own,
        T others,
        Func<T, TMeaning> meaning,
        Func<T, T, T> join,
        Func<T, (HistoryLimits, HistoryLimits, HistoryLimits)>? show = null
    )
    {
        var same = EqualityComparer<TMeaning>.Default;
        if (same.Equals(meaning(own), meaning(others)))
        {
            return own;
        }
        var result = _newer switch
        {
            MergeSide.Open => own,
            MergeSide.Other => others,
            _ => join(own, others),
        };
        var isOpen = same.Equals(meaning(result), meaning(own));
        Add(
            kind,
            isOpen ? MergeSide.Open : MergeSide.Other,
            new(!isOpen, !same.Equals(meaning(result), meaning(others)), true),
            limits: show?.Invoke(result)
        );
        return isOpen ? own : result;
    }

    private static HistoryLimits Limits(int? items, long? size) =>
        new(items is >= 0 ? items : null, size is >= 0 ? size : null);

    /// <summary>-1 and no value are no limit.</summary>
    private static long Unlimited(long? limit) =>
        limit is null or < 0 ? long.MaxValue : limit.Value;

    private static int? Highest(int? one, int? two) => Unlimited(one) >= Unlimited(two) ? one : two;

    private static long? Highest(long? one, long? two) =>
        Unlimited(one) >= Unlimited(two) ? one : two;

    /// <summary>
    /// Takes the group a newer setting names, else one that is there, else the one that is used, else the lower
    /// UUID.
    /// </summary>
    private static MergeSide ChooseGroup(
        (DateTime? Changed, Guid? Id, bool IsUsed) own,
        (DateTime? Changed, Guid? Id, bool IsUsed) others
    )
    {
        var order = MergeTime.Compare(own.Changed, others.Changed);
        order = order != 0 ? order : (own.Id is not null).CompareTo(others.Id is not null);
        order = order != 0 ? order : own.IsUsed.CompareTo(others.IsUsed);
        order = order != 0 ? order : Nullable.Compare(others.Id, own.Id);
        return order >= 0 ? MergeSide.Open : MergeSide.Other;
    }

    private void AddGroup(
        PlaceMerger places,
        MergeSettingKind kind,
        (Guid? Id, bool IsUsed) result,
        (Guid? Id, bool IsUsed) own,
        (Guid? Id, bool IsUsed) others
    )
    {
        if (own != others)
        {
            // The result can have the group of one version although the other setting is newer.
            var isOpen = IsSame(own);
            Differences.Add(
                new MergeSetting
                {
                    Kind = kind,
                    Source = isOpen ? MergeSide.Open : MergeSide.Other,
                    ChangesDatabase = !isOpen,
                    IsLost = false,
                    OpenValue = Name(own, id => _open.Groups.GetValueOrDefault(id)?.Group),
                    OtherValue = Name(others, id => _other.Groups.GetValueOrDefault(id)?.Group),
                    NewValue = Name(result, id => places.Find(id)?.Node),
                }
            );
        }

        bool IsSame((Guid? Id, bool IsUsed) each) =>
            (each.Id ?? Guid.Empty, each.IsUsed) == (result.Id ?? Guid.Empty, result.IsUsed);

        static string? Name((Guid? Id, bool IsUsed) each, Func<Guid, KdbxGroup?> find) =>
            each is { IsUsed: true, Id: { } id } ? find(id)?.Name : null;
    }

    /// <summary>The group a setting names, if the version has it.</summary>
    private static Guid? Existing(SideIndex side, Guid? id) =>
        side.Translate(id) is { } known && side.Groups.ContainsKey(known) ? known : null;

    /// <summary>The group of one version if the result has it, else that of the other, else none.</summary>
    private static Guid? Alive(
        PlaceMerger places,
        MergeSide side,
        Guid? own,
        Guid? others,
        Guid? stated
    )
    {
        var (first, second) = side == MergeSide.Open ? (own, others) : (others, own);
        return places.Find(first)?.Id
            ?? places.Find(second)?.Id
            ?? (stated is null ? null : Guid.Empty);
    }
}
