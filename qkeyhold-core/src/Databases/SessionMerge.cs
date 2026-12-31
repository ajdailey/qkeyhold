using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Databases;

/// <summary>
/// A merge that waits for the answer of the user. It holds the other version in memory until it is applied or
/// disposed, or the session ends.
/// </summary>
public sealed class SessionMerge : IDisposable
{
    private readonly IOpenDatabase _other;
    private readonly IDisposable _hold;

    /// <summary>Guards the two below: whoever comes first decides about the key of the file.</summary>
    private readonly Lock _gate = new();
    private bool _isKeyTaken;
    private bool _isDisposed;

    /// <summary>Takes over a plan.</summary>
    /// <param name="state">The session, whose end clears the other version.</param>
    /// <param name="plan">The plan.</param>
    /// <param name="other">The other version.</param>
    /// <param name="stamp">Its stamp.</param>
    /// <param name="file">Its key, or null when it is that of the session.</param>
    /// <param name="dropped">What it ends of a change in doubt.</param>
    /// <exception cref="ObjectDisposedException">The session ended; everything is cleared.</exception>
    internal SessionMerge(
        SessionState state,
        IMergePlan plan,
        IOpenDatabase other,
        DatabaseStamp stamp,
        SessionFileKey? file,
        DroppedKeyChange dropped
    )
    {
        (State, Plan, _other, Stamp, FileKey) = (state, plan, other, stamp, file);
        HasOtherKey = file?.IsOther == true;
        DroppedKeyChange = dropped;
        _hold = state.Hold(file is null ? [plan, other] : [plan, other, file.Key]);
    }

    /// <inheritdoc cref="IMergePlan.Items"/>
    public IReadOnlyList<MergeItem> Items => Plan.Items;

    /// <inheritdoc cref="IMergePlan.Settings"/>
    public IReadOnlyList<MergeSetting> Settings => Plan.Settings;

    /// <inheritdoc cref="IMergePlan.IsEmpty"/>
    public bool IsEmpty => Plan.IsEmpty;

    /// <inheritdoc cref="IMergePlan.ChangesDatabase"/>
    public bool ChangesDatabase => Plan.ChangesDatabase;

    /// <inheritdoc cref="IMergePlan.HasOtherRoot"/>
    public bool HasOtherRoot => Plan.HasOtherRoot;

    /// <inheritdoc cref="IMergePlan.OtherKeyChanged"/>
    public DateTime? OtherKeyChanged => Plan.OtherKeyChanged;

    /// <summary>
    /// Whether the file has another password or key file than the session. Ask the user then which of the two
    /// the database shall have, for <see cref="DatabaseSession.ApplyMergeAsync"/>. A new salt or cost alone,
    /// which other programs make with each save, is none.
    /// </summary>
    public bool HasOtherKey { get; }

    /// <summary>
    /// What the merge ends of a change of the key that is in doubt, because neither version of that save is in
    /// place and the file has not got it in another way. Tell the user.
    /// </summary>
    public DroppedKeyChange DroppedKeyChange { get; }

    internal SessionFileKey? FileKey { get; }

    internal SessionState State { get; }

    internal IMergePlan Plan { get; }

    internal DatabaseStamp Stamp { get; }

    /// <summary>
    /// Clears the other version. The open database stays as it is. While the merge is applied it ends that
    /// with nothing changed, or comes too late and has no effect.
    /// </summary>
    public void Dispose()
    {
        _hold.Dispose();
        Plan.Dispose();
        _other.Dispose();
        lock (_gate)
        {
            _isDisposed = true;
            if (!_isKeyTaken)
            {
                FileKey?.Key.Dispose();
            }
        }
    }

    /// <summary>
    /// Leaves the key of the file to the session, before anything changes: a dispose does not clear it from
    /// here on.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The plan was disposed.</exception>
    internal void TakeKey()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            _isKeyTaken = true;
        }
    }

    /// <summary>Takes it back when nothing was applied, and clears it after a dispose in between.</summary>
    internal void GiveKeyBack()
    {
        lock (_gate)
        {
            _isKeyTaken = false;
            if (_isDisposed)
            {
                FileKey?.Key.Dispose();
            }
        }
    }
}

/// <summary>What a merge ends of a change of the key that is in doubt.</summary>
public enum DroppedKeyChange
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>The new cost of the key derivation. The password is the same.</summary>
    Cost,

    /// <summary>The new password or key file: it does not hold.</summary>
    Credentials,
}

/// <summary>The outcome of <see cref="DatabaseSession.PlanMergeAsync"/>.</summary>
public abstract record MergeResult
{
    private MergeResult() { }

    /// <summary>There is a plan.</summary>
    /// <param name="Merge">The receiver shows it and disposes it.</param>
    public sealed record Planned(SessionMerge Merge) : MergeResult;

    /// <summary>The file has the version the session is based on, or one it saved.</summary>
    public sealed record Unchanged : MergeResult;

    /// <summary>
    /// The key of the session does not open the file. Ask for its password and key file and call again. They can
    /// be the ones the user knows: other programs make a new salt with each save, and nobody can tell that
    /// from another password without asking. So do not say that the password was changed.
    /// </summary>
    /// <param name="Error">
    /// <see cref="DatabaseError.WrongKey"/> or <see cref="DatabaseError.WrongKeyOrDamaged"/>.
    /// </param>
    public sealed record NeedsKey(DatabaseError Error) : MergeResult;

    /// <summary>The store did not give the file.</summary>
    /// <param name="Error">Why.</param>
    public sealed record NotLoaded(LoadError Error) : MergeResult;

    /// <summary>The key file is missing, too large or cannot be read.</summary>
    public sealed record NoKeyFile : MergeResult;

    /// <summary>The file was read and not opened.</summary>
    /// <param name="Result">
    /// An <see cref="OpenResult.OverLimit"/> or <see cref="OpenResult.Refused"/>.
    /// </param>
    public sealed record NotOpened(OpenResult Result) : MergeResult;

    /// <summary>The two versions cannot be merged.</summary>
    /// <param name="Reason">Why. Never <see cref="MergeRefusal.InUse"/>.</param>
    public sealed record Refused(MergeRefusal Reason) : MergeResult;
}
