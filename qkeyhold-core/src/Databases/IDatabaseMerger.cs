namespace QKeyhold.Core.Databases;

/// <summary>
/// Merges two versions of a database in two steps: a plan, which changes neither, and its
/// <see cref="IMergePlan.Apply"/>. The README of the engine has the rules. Both steps block for seconds
/// with a large database: call them from a worker.
/// </summary>
public interface IDatabaseMerger
{
    /// <summary>
    /// Plans the merge of another version into an open database. Edits go on meanwhile, but for as long as
    /// the database is copied in memory.
    /// </summary>
    /// <param name="database">The open database, which would change.</param>
    /// <param name="other">The other version. Nobody else uses it, and it stays open as long as the plan.</param>
    /// <param name="cancel">Ends the work; <see cref="OperationCanceledException"/> follows.</param>
    /// <exception cref="ObjectDisposedException">One of the two was disposed.</exception>
    MergePlanResult Plan(IOpenDatabase database, IOpenDatabase other, CancellationToken cancel);
}

/// <summary>The outcome of <see cref="IDatabaseMerger.Plan"/>.</summary>
public abstract record MergePlanResult
{
    private MergePlanResult() { }

    /// <summary>There is a plan.</summary>
    /// <param name="Plan">The receiver disposes it.</param>
    public sealed record Planned(IMergePlan Plan) : MergePlanResult;

    /// <summary>The two cannot be merged. Both are as before.</summary>
    /// <param name="Reason">Why.</param>
    public sealed record Refused(MergeRefusal Reason) : MergePlanResult;
}

/// <summary>Why two versions cannot be merged.</summary>
public enum MergeRefusal
{
    /// <summary>The open database is for reading only; <see cref="IOpenDatabase.ReadOnlyReasons"/> says why.</summary>
    ReadOnly,

    /// <summary>The other version holds something this program could lose, so it is for reading only.</summary>
    OtherReadOnly,

    /// <summary>
    /// One of the two has two groups or two entries with the same UUID, so nobody can tell which belong
    /// together.
    /// </summary>
    RepeatedId,

    /// <summary>The root group of one is a group below the root in the other.</summary>
    RootMoved,

    /// <summary>The result would be larger or deeper than this program can open.</summary>
    TooLarge,

    /// <summary>The computer has too little free memory.</summary>
    NotEnoughMemory,

    /// <summary>An edit runs. Try again.</summary>
    InUse,
}

/// <summary>
/// What a merge will do. Show it and ask before <see cref="Apply"/>. The names in it are private: they
/// belong in no log. Any thread may dispose it, which makes it useless and changes no database.
/// </summary>
public interface IMergePlan : IDisposable
{
    /// <summary>The groups and entries that are not the same in both, groups before their content.</summary>
    IReadOnlyList<MergeItem> Items { get; }

    /// <summary>What else is not the same: settings, icons and data of other programs.</summary>
    IReadOnlyList<MergeSetting> Settings { get; }

    /// <summary>
    /// Whether both hold the same, encrypted in the same way but for the key. Traces of use can differ, such as
    /// the time of the last access and which groups are open.
    /// </summary>
    bool IsEmpty { get; }

    /// <summary>
    /// Whether the open database gets something from the other version, or something of that is gone for good.
    /// </summary>
    bool ChangesDatabase { get; }

    /// <summary>The other version has another root group, so it can be another database.</summary>
    bool HasOtherRoot { get; }

    /// <summary>
    /// When password or key file of the other version changed, if later than those of the open database, else
    /// null.
    /// </summary>
    DateTime? OtherKeyChanged { get; }

    /// <summary>
    /// Does exactly what the plan says, as one edit, or nothing at all. Afterwards
    /// the plan is used up, every group and entry can be another object, and the other version is not
    /// needed any more.
    /// </summary>
    /// <param name="key">
    /// The version whose key the caller saves the result with. Its cipher, compression and key derivation go
    /// with it.
    /// </param>
    /// <param name="isEdit">
    /// Whether an empty plan counts as an edit too, because the file does not have that key. Otherwise it is
    /// none.
    /// </param>
    /// <param name="adopt">
    /// Runs right after the change, before anybody can copy or edit the database. It must not fail.
    /// </param>
    /// <param name="cancel">Ends the work; <see cref="OperationCanceledException"/> follows.</param>
    /// <returns>Anything but <see cref="MergeOutcome.Applied"/> left the database as it was.</returns>
    /// <exception cref="InvalidOperationException">Another operation uses the database.</exception>
    /// <exception cref="ObjectDisposedException">The plan or a database was disposed.</exception>
    MergeOutcome Apply(MergeSide key, bool isEdit, Action adopt, CancellationToken cancel);
}

/// <summary>The outcome of <see cref="IMergePlan.Apply"/>.</summary>
public enum MergeOutcome
{
    /// <summary>The database has the result.</summary>
    Applied,

    /// <summary>
    /// One of the two was edited since the plan was made, or the file has a third version. Make a new plan.
    /// </summary>
    Outdated,

    /// <summary>
    /// Only from a session: the file cannot be read, so nobody knows whether it still has the version of the
    /// plan. The plan can be applied later.
    /// </summary>
    Unreadable,

    /// <summary>The open database has no room for the result: replaced values count until it is closed.</summary>
    TooLarge,

    /// <summary>The computer has too little free memory.</summary>
    NotEnoughMemory,
}
