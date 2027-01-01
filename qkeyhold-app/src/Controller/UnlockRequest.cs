using System.Globalization;
using QKeyhold.App.Browse;
using QKeyhold.App.View;
using QKeyhold.Core.Databases;
using QKeyhold.Core.IO;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;

namespace QKeyhold.App.Controller;

/// <summary>What an unlock gave. A dispose clears the database in it.</summary>
/// <param name="Result">The outcome.</param>
internal sealed record UnlockOutcome(SessionResult Result) : IDisposable
{
    /// <summary>The groups and entries; null when nothing was opened.</summary>
    internal DatabaseList? List { get; init; }

    /// <summary>The places of all entries in the first order.</summary>
    internal int[] Sorted { get; init; } = [];

    /// <summary>Which groups are open.</summary>
    internal bool[] Expanded { get; init; } = [];

    /// <summary>The groups that show.</summary>
    internal int[] Visible { get; init; } = [];

    /// <summary>Clears the database.</summary>
    public void Dispose() => (Result as SessionResult.Opened)?.Session.Dispose();
}

/// <summary>
/// One try to open a database, with everything a view needs to show it. It owns the password and clears it
/// as soon as the key is derived, or when the try ends in any other way.
/// </summary>
/// <param name="desk">Opens the database.</param>
/// <param name="upkeep">Knows the sessions that still end.</param>
/// <param name="database">The database.</param>
/// <param name="password">
/// What was typed; this object disposes it. Nothing typed is null for the session beside a key file, and an
/// empty password without one.
/// </param>
/// <param name="keyFile">The key file or null.</param>
/// <param name="limits">The most the key derivation may cost.</param>
/// <param name="order">The first order of the entries.</param>
internal sealed class UnlockRequest(
    DatabaseDesk desk,
    Upkeep upkeep,
    DatabaseReference database,
    SecretText password,
    SteadyFile? keyFile,
    KeyDerivationLimits limits,
    EntryOrder order
) : IDisposable
{
    /// <summary>Of the user interface, not of the worker.</summary>
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    /// <summary>Whether something was typed.</summary>
    internal bool HasPassword { get; } = !password.Span.IsEmpty;

    /// <summary>Clears the password.</summary>
    public void Dispose() => password.Dispose();

    /// <summary>Runs the try, once.</summary>
    /// <param name="cancel">Ends it.</param>
    /// <returns>The receiver disposes it.</returns>
    internal async Task<UnlockOutcome?> RunAsync(CancellationToken cancel)
    {
        SessionResult result;
        try
        {
            await upkeep
                .EndedAsync(desk.Places.AddressText(database), cancel)
                .ConfigureAwait(false);
            result = await DatabaseSession
                .OpenAsync(
                    desk.Services,
                    database,
                    HasPassword || keyFile is null ? password : null,
                    keyFile,
                    limits,
                    cancel
                )
                .ConfigureAwait(false);
        }
        finally
        {
            Dispose();
        }
        if (result is not SessionResult.Opened(var session))
        {
            return new UnlockOutcome(result);
        }
        try
        {
            var list = session.Database.List(cancel)
                ?? throw new InvalidOperationException("A new database is being edited.");
            var expanded = GroupRows.Expanded(list);
            return new UnlockOutcome(result)
            {
                List = list,
                Sorted = EntrySorter.Sort(list.Entries, order, _culture, cancel),
                Expanded = expanded,
                Visible = GroupRows.Visible(list, expanded),
            };
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }
}
