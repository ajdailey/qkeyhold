using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Editing;

/// <summary>
/// Refuses an edit after which the database has more parts than the writer and the reader take. An
/// edit that adds nothing to a count passes, also above its limit.
/// </summary>
/// <param name="database">The database.</param>
internal sealed class ModelCounter(KdbxDatabase database)
{
    /// <summary>
    /// At least what the database has, or null when unknown. The model is counted only when this comes
    /// to a limit, so that many edits of a large database do not each go through all of it.
    /// </summary>
    private ModelCount? _most;

    /// <summary>Set on any thread, also while an edit counts.</summary>
    private volatile bool _isStale;

    /// <summary>The most elements a move adds: the times, one of them and the previous group.</summary>
    internal static ModelCount Moved { get; } = ModelCount.OfElements(3);

    /// <summary>Checks a move, which adds nothing when only the order changes.</summary>
    internal void CheckMove(KdbxGroup parent, KdbxGroup target)
    {
        if (parent != target)
        {
            Check(Moved);
        }
    }

    /// <summary>Checks an edit before its first change.</summary>
    /// <param name="difference">What it adds, without what it removes.</param>
    internal void Check(ModelCount difference)
    {
        if (_isStale)
        {
            _isStale = false;
            _most = null;
        }
        if (_most is not { } most || !Fits(most, difference))
        {
            most = ModelCount.Of(database);
            if (!Fits(most, difference))
            {
                throw new KdbxException(DatabaseError.TooLarge);
            }
        }
        // The edit can still fail, so what it removes does not count.
        _most = new ModelCount(
            most.Groups + Math.Max(0, difference.Groups),
            most.Entries + Math.Max(0, difference.Entries),
            most.Attachments + Math.Max(0, difference.Attachments),
            most.Unknown + Math.Max(0, difference.Unknown),
            most.Elements + Math.Max(0, difference.Elements)
        );
    }

    /// <summary>Has the model counted again, after a change nobody checked.</summary>
    internal void Forget() => _isStale = true;

    private bool Fits(ModelCount most, ModelCount difference)
    {
        var budget = database.Pool.Budget;
        return Fits(most.Groups, difference.Groups, budget.MostObjects)
            && Fits(most.Entries, difference.Entries, budget.MostObjects)
            && Fits(most.Attachments, difference.Attachments, budget.MostObjects)
            && Fits(most.Unknown, difference.Unknown, budget.MostObjects)
            && Fits(most.Elements, difference.Elements, budget.MostElements);
    }

    private static bool Fits(long most, long difference, int limit) =>
        difference <= 0 || most + difference <= limit;
}
