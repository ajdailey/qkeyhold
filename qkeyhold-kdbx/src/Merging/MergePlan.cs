using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>A plan with the whole content of the result.</summary>
/// <param name="database">The open database.</param>
/// <param name="other">The other version, whose values the content has until the plan is applied.</param>
/// <param name="merged">The content. Its objects are of the plan alone.</param>
/// <param name="objects">The memory its objects take more than those they replace.</param>
internal sealed class MergePlan(
    KdbxDatabase database,
    KdbxDatabase other,
    KdbxDatabase merged,
    long objects
) : IMergePlan
{
    private readonly long _revision = merged.Revision;
    private readonly long _otherRevision = other.Revision;

    /// <summary>Set on any thread.</summary>
    private volatile bool _isDisposed;

    /// <summary>Set before the content of the plan changes.</summary>
    private bool _isUsed;

    /// <inheritdoc/>
    public required IReadOnlyList<MergeItem> Items { get; init; }

    /// <inheritdoc/>
    public required IReadOnlyList<MergeSetting> Settings { get; init; }

    /// <inheritdoc/>
    public bool IsEmpty => Items.Count == 0 && Settings.Count == 0;

    /// <inheritdoc/>
    public bool ChangesDatabase =>
        Items.Any(item => item.ChangesDatabase) || Settings.Any(setting => setting.ChangesDatabase);

    /// <inheritdoc/>
    public required bool HasOtherRoot { get; init; }

    /// <inheritdoc/>
    public required DateTime? OtherKeyChanged { get; init; }

    /// <summary>The content of the result, for tests.</summary>
    internal KdbxDatabase Merged => merged;

    /// <inheritdoc/>
    public MergeOutcome Apply(MergeSide key, bool isEdit, Action adopt, CancellationToken cancel)
    {
        using var use = database.UseForEdit();
        ObjectDisposedException.ThrowIf(_isDisposed || _isUsed, this);
        ObjectDisposedException.ThrowIf(database.IsClosed, database);
        ObjectDisposedException.ThrowIf(other.IsClosed, other);
        if (database.Revision != _revision || other.Revision != _otherRevision)
        {
            return MergeOutcome.Outdated;
        }
        var isKeyOfOther = key == MergeSide.Other;
        if (IsEmpty && !isEdit && !isKeyOfOther)
        {
            _isUsed = true;
            database.MarkSaved(Header(database.Header, other.Header, key));
            adopt();
            return MergeOutcome.Applied;
        }
        DatabaseHeader header;
        var mark = database.Pool.Start();
        try
        {
            database.Pool.Budget.Retain(objects);
            var import = new ModelImport(merged, database.Pool);
            import.Copy(cancel);
            cancel.ThrowIfCancellationRequested();
            // From here on only a lack of memory can end it, and the database is as before until the end.
            _isUsed = true;
            import.Replace();
            // Both can have changed since the plan, by a save, which is no edit.
            merged.Meta.MasterKeyChanged = (isKeyOfOther ? other : database).Meta.MasterKeyChanged;
            header = Header(database.Header, other.Header, key);
        }
        catch (Exception e)
        {
            database.Pool.Undo(mark);
            if (Outcome(e) is { } outcome)
            {
                return outcome;
            }
            throw;
        }
        database.MarkSaved(header);
        database.Take(merged);
        database.NoteEdit();
        database.Counter.Forget();
        adopt();
        return MergeOutcome.Applied;
    }

    /// <summary>What a failure of the change means for the caller, or null for one that nobody expects.</summary>
    internal static MergeOutcome? Outcome(Exception failure) =>
        failure switch
        {
            KdbxException { Error: DatabaseError.TooLarge } => MergeOutcome.TooLarge,
            OutOfMemoryException => MergeOutcome.NotEnoughMemory,
            _ => null,
        };

    /// <summary>
    /// The header of the result: the encryption goes with the key, and no save lowers the version.
    /// </summary>
    internal static DatabaseHeader Header(DatabaseHeader open, DatabaseHeader other, MergeSide key)
    {
        var isHigher = (other.Major, other.Minor).CompareTo((open.Major, open.Minor)) > 0;
        return (key == MergeSide.Open ? open : other) with
        {
            Major = isHigher ? other.Major : open.Major,
            Minor = isHigher ? other.Minor : open.Minor,
        };
    }

    /// <summary>Makes the plan useless. The values belong to the two databases, which clear them.</summary>
    public void Dispose() => _isDisposed = true;
}
