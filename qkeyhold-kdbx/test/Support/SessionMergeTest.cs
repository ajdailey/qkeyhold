using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>A session whose file another program saved with a password of its own.</summary>
public abstract class SessionMergeTest : RecoveryTest
{
    /// <summary>For the last change of the key: two in the same second would have the same time.</summary>
    private protected static DateTime Early { get; } = new(2025, 1, 2, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// A database with the entry "ours", whose file another session gave the entry "theirs" and a key of this
    /// password with a new salt.
    /// </summary>
    private protected async Task<DatabaseSession> ConflictAsync(string password)
    {
        await CreateAsync();
        var session = await OpenAsync();
        AddEntry(session, "ours");
        await ChangeAsync(password, "theirs");
        return session;
    }

    private protected async Task ChangeAsync(string password, string? title)
    {
        using var other = await OpenAsync();
        if (title is not null)
        {
            AddEntry(other, title);
        }
        using var text = new SecretText(password);
        Assert.Equal(
            typeof(SaveResult.Saved),
            Assert
                .IsType<KeyChangeResult.Done>(
                    await other.ChangeKeyAsync(text, null, null, false, Cancel)
                )
                .Save.GetType()
        );
    }

    private protected static async Task<MergeResult> TryPlanAsync(
        DatabaseSession session,
        string? password,
        CancellationToken? cancel = null
    )
    {
        using var text = password is null ? null : new SecretText(password);
        return await session.PlanMergeAsync(
            text,
            null,
            KeyDerivationLimits.Default,
            cancel ?? Cancel
        );
    }

    private protected static async Task<SessionMerge> PlanAsync(
        DatabaseSession session,
        string? password
    ) => Assert.IsType<MergeResult.Planned>(await TryPlanAsync(session, password)).Merge;
}
