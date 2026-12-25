using System.Security.Cryptography;
using QKeyhold.Core.Security;

namespace QKeyhold.Kdbx.Model;

/// <summary>
/// Compares two databases by everything a save has to keep. Left out are the version, cipher, compression
/// and key derivation of the header, which the caller compares, the cipher of the protected values, the generator, the numbers of
/// attachments with contents nothing refers to, and the places of unknown elements among the known ones.
/// </summary>
/// <remarks>
/// <c>ModelComparisonTests</c> plants a difference in every property of the model, so a new property
/// without a line here fails a test.
/// </remarks>
/// <param name="cancel">Ends the work.</param>
internal sealed class ContentComparison(CancellationToken cancel) : IDisposable
{
    /// <summary>A part of the other value: a function that reads one cannot take the span along.</summary>
    private readonly SecretBytes _part = new(1 << 16);

    /// <summary>
    /// Pairs of contents that were compared: thousands of versions can share a large attachment.
    /// </summary>
    private readonly HashSet<(SecretValue, SecretValue)> _same = [];

    /// <summary>Tells whether both hold the same.</summary>
    /// <exception cref="ObjectDisposedException">One of the two was disposed.</exception>
    internal bool AreSame(KdbxDatabase one, KdbxDatabase other) =>
        IsSame(one.FileHeader, other.FileHeader)
        && All(one.UnknownInnerFields, other.UnknownInnerFields, (a, b) =>
            a.Id == b.Id && IsSame(a.Value, b.Value)
        )
        && one.ReadOnlyReasons.SequenceEqual(other.ReadOnlyReasons)
        && Unknown(one, other)
        && IsSame(one.Meta, other.Meta)
        && Unknown(one.Root, other.Root)
        && IsSame(one.Root.Group, other.Root.Group)
        && List(one.Root.DeletedObjects, other.Root.DeletedObjects, (a, b) =>
            Unknown(a, b) && a.Id == b.Id && IsSame(a.DeletionTime, b.DeletionTime)
        );

    private static bool IsSame(KdbxHeader one, KdbxHeader other) =>
        All(one.UnknownFields, other.UnknownFields, (a, b) =>
            a.Id == b.Id && a.Value.Span.SequenceEqual(b.Value.Span)
        )
        && Both(one.PublicCustomData, other.PublicCustomData, (a, b) =>
            All(a.Items, b.Items, (x, y) =>
                (x.Type, x.Name) == (y.Type, y.Name) && x.Value.Span.SequenceEqual(y.Value.Span)
            )
        );

    private bool IsSame(KdbxMeta one, KdbxMeta other) =>
        Unknown(one, other)
        && IsSame(one.SettingsChanged, other.SettingsChanged)
        && one.DatabaseName == other.DatabaseName
        && IsSame(one.DatabaseNameChanged, other.DatabaseNameChanged)
        && one.DatabaseDescription == other.DatabaseDescription
        && IsSame(one.DatabaseDescriptionChanged, other.DatabaseDescriptionChanged)
        && one.DefaultUserName == other.DefaultUserName
        && IsSame(one.DefaultUserNameChanged, other.DefaultUserNameChanged)
        && one.MaintenanceHistoryDays == other.MaintenanceHistoryDays
        && one.Color == other.Color
        && IsSame(one.MasterKeyChanged, other.MasterKeyChanged)
        && one.MasterKeyChangeRec == other.MasterKeyChangeRec
        && one.MasterKeyChangeForce == other.MasterKeyChangeForce
        && one.MasterKeyChangeForceOnce == other.MasterKeyChangeForceOnce
        && Both(one.MemoryProtection, other.MemoryProtection, (a, b) =>
            Unknown(a, b)
            && (a.Title, a.UserName, a.Password, a.Url, a.Notes)
                == (b.Title, b.UserName, b.Password, b.Url, b.Notes)
        )
        && List(one.CustomIcons, other.CustomIcons, (a, b) =>
            Unknown(a, b)
            && a.Id == b.Id
            && IsSame(a.Data, b.Data)
            && a.Name == b.Name
            && IsSame(a.LastModificationTime, b.LastModificationTime)
        )
        && one.RecycleBinEnabled == other.RecycleBinEnabled
        && one.RecycleBin == other.RecycleBin
        && IsSame(one.RecycleBinChanged, other.RecycleBinChanged)
        && one.EntryTemplatesGroup == other.EntryTemplatesGroup
        && IsSame(one.EntryTemplatesGroupChanged, other.EntryTemplatesGroupChanged)
        && one.HistoryMaxItems == other.HistoryMaxItems
        && one.HistoryMaxSize == other.HistoryMaxSize
        && one.LastSelectedGroup == other.LastSelectedGroup
        && one.LastTopVisibleGroup == other.LastTopVisibleGroup
        && List(one.CustomData, other.CustomData, IsSame);

    private bool IsSame(KdbxCustomData one, KdbxCustomData other) =>
        Unknown(one, other)
        && one.Key == other.Key
        && IsSame(one.Value, other.Value)
        && IsSame(one.LastModificationTime, other.LastModificationTime);

    private bool IsSame(KdbxGroup one, KdbxGroup other)
    {
        // Not recursive for the groups: a chain of them can be deep.
        var open = new Stack<(KdbxGroup, KdbxGroup)>([(one, other)]);
        while (open.TryPop(out var pair))
        {
            var (a, b) = pair;
            if (
                !(
                    Unknown(a, b)
                    && a.Id == b.Id
                    && a.Name == b.Name
                    && a.Notes == b.Notes
                    && a.Icon == b.Icon
                    && a.CustomIcon == b.CustomIcon
                    && Both(a.Times, b.Times, IsSame)
                    && a.IsExpanded == b.IsExpanded
                    && a.DefaultAutoTypeSequence == b.DefaultAutoTypeSequence
                    && a.EnableAutoType == b.EnableAutoType
                    && a.EnableSearching == b.EnableSearching
                    && a.LastTopVisibleEntry == b.LastTopVisibleEntry
                    && a.PreviousParentGroup == b.PreviousParentGroup
                    && IsSame(a.Tags, b.Tags)
                    && List(a.CustomData, b.CustomData, IsSame)
                    && All(a.EntryList, b.EntryList, IsSame)
                    && a.GroupList.Count == b.GroupList.Count
                )
            )
            {
                return false;
            }
            foreach (var child in a.GroupList.Zip(b.GroupList))
            {
                open.Push(child);
            }
        }
        return true;
    }

    private bool IsSame(KdbxTimes one, KdbxTimes other) =>
        Unknown(one, other)
        && IsSame(one.Created, other.Created)
        && IsSame(one.Modified, other.Modified)
        && IsSame(one.Accessed, other.Accessed)
        && IsSame(one.Expiry, other.Expiry)
        && one.Expires == other.Expires
        && one.UsageCount == other.UsageCount
        && IsSame(one.LocationChanged, other.LocationChanged);

    private bool IsSame(KdbxEntry one, KdbxEntry other)
    {
        cancel.ThrowIfCancellationRequested();
        return Unknown(one, other)
            && one.Id == other.Id
            && one.Icon == other.Icon
            && one.CustomIcon == other.CustomIcon
            && one.ForegroundColor == other.ForegroundColor
            && one.BackgroundColor == other.BackgroundColor
            && one.OverrideUrl == other.OverrideUrl
            && one.QualityCheck == other.QualityCheck
            && IsSame(one.Tags, other.Tags)
            && one.PreviousParentGroup == other.PreviousParentGroup
            && Both(one.Times, other.Times, IsSame)
            && All(one.FieldList, other.FieldList, (a, b) =>
                Unknown(a, b) && a.Key == b.Key && IsSame(a.Value, b.Value)
            )
            && All(one.AttachmentList, other.AttachmentList, (a, b) =>
                Unknown(a, b) && a.Name == b.Name && IsSameContent(a.Content, b.Content)
            )
            && Both(one.AutoType, other.AutoType, IsSame)
            && List(one.CustomData, other.CustomData, IsSame)
            // As deep as the reader allows.
            && List(one.History, other.History, IsSame);
    }

    private bool IsSame(KdbxAutoType one, KdbxAutoType other) =>
        Unknown(one, other)
        && one.Enabled == other.Enabled
        && one.Obfuscation == other.Obfuscation
        && one.DefaultSequence == other.DefaultSequence
        && All(one.WindowList, other.WindowList, (a, b) =>
            Unknown(a, b) && a.Window == b.Window && a.Sequence == b.Sequence
        );

    private static bool IsSame(string? one, string? other) => one == other;

    private bool Unknown(KdbxNode one, KdbxNode other) =>
        All(one.UnknownElements, other.UnknownElements, IsSame);

    private bool IsSame(UnknownElement one, UnknownElement other) =>
        one.Name == other.Name
        && All(one.Attributes, other.Attributes, (a, b) => a == b)
        && All(one.Content, other.Content, (a, b) =>
            IsSame(a.Text, b.Text) && Both(a.Element, b.Element, IsSame)
        );

    private bool IsSameContent(SecretValue? one, SecretValue? other)
    {
        if (one is null || other is null)
        {
            return one == other;
        }
        if (_same.Contains((one, other)))
        {
            return true;
        }
        if (!IsSame(one, other))
        {
            return false;
        }
        _same.Add((one, other));
        return true;
    }

    /// <summary>The format stores whole seconds; KDBX 3.1 can have parts of one.</summary>
    private static bool IsSame(DateTime? one, DateTime? other) =>
        one?.Ticks / TimeSpan.TicksPerSecond == other?.Ticks / TimeSpan.TicksPerSecond;

    private bool IsSame(SecretValue? one, SecretValue? other)
    {
        if (one is null || other is null)
        {
            return one == other;
        }
        cancel.ThrowIfCancellationRequested();
        if (one.IsProtected != other.IsProtected || one.Length != other.Length)
        {
            return false;
        }
        for (var at = 0; at < one.Length; at += _part.Length)
        {
            var from = at;
            var count = other.Read(bytes =>
            {
                var part = bytes[from..Math.Min(from + _part.Length, bytes.Length)];
                part.CopyTo(_part.Span);
                return part.Length;
            });
            if (
                !one.Read(bytes =>
                    CryptographicOperations.FixedTimeEquals(
                        bytes.Slice(from, count),
                        _part.Span[..count]
                    )
                )
            )
            {
                return false;
            }
        }
        return true;
    }

    public void Dispose() => _part.Dispose();

    private bool List<T>(KdbxList<T>? one, KdbxList<T>? other, Func<T, T, bool> isSame) =>
        Both(one, other, (a, b) => Unknown(a, b) && All(a.ItemList, b.ItemList, isSame));

    private static bool All<T>(
        IReadOnlyList<T> one,
        IReadOnlyList<T> other,
        Func<T, T, bool> isSame
    )
    {
        if (one.Count != other.Count)
        {
            return false;
        }
        for (var i = 0; i < one.Count; i++)
        {
            if (!isSame(one[i], other[i]))
            {
                return false;
            }
        }
        return true;
    }

    private static bool Both<T>(T? one, T? other, Func<T, T, bool> isSame)
        where T : class => one is null || other is null ? one == other : isSame(one, other);
}
