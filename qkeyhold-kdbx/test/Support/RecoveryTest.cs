using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>Sessions with recovery files.</summary>
public abstract class RecoveryTest : SessionTest
{
    /// <summary>The name of a file beside the database that a save has kept.</summary>
    private protected const string Kept = "qkeyhold-unsaved-0123456789abcdef.kdbx";

    /// <summary>The recovery files, without locks and temporary files.</summary>
    private protected string[] Files() => Found("*.kdbx");

    /// <summary>Everything in their folder.</summary>
    private protected string[] Everything() => Found("*");

    /// <summary>Opens the database, adds entries and writes the recovery file.</summary>
    private protected async Task<DatabaseSession> EditAsync(
        DatabaseServices? services = null,
        params string[] titles
    )
    {
        var session = await OpenAsync(services: services);
        foreach (var title in titles)
        {
            AddEntry(session, title);
        }
        Assert.Equal(RecoveryResult.Written, session.WriteRecovery(Cancel));
        return session;
    }

    /// <summary>What the next unlock finds. No file may be left out.</summary>
    private protected async Task<string[][]> FindAsync(string password = Fixture.Password)
    {
        using var session = await OpenAsync(password);
        using var found = await UnsavedVersions.FindAsync(session, Cancel).Bounded();
        Assert.Empty(found.Skipped);
        var titles = new List<string[]>();
        foreach (var version in found.Versions)
        {
            using var opened = Opened(await UnsavedVersions.OpenAsync(session, version, Cancel));
            titles.Add(Titles(opened));
        }
        return [.. titles];
    }

    /// <summary>The only version the session finds. No file may be left out.</summary>
    private protected static async Task<UnsavedVersion> OneAsync(DatabaseSession session)
    {
        var found = await UnsavedVersions.FindAsync(session, Cancel).Bounded();
        Assert.Empty(found.Skipped);
        return Assert.Single(found.Versions);
    }

    /// <summary>The files the session finds nothing in, with the reasons. No version may be there.</summary>
    private protected static async Task<SkipReason[]> SkippedAsync(DatabaseSession session)
    {
        using var found = await UnsavedVersions.FindAsync(session, Cancel).Bounded();
        Assert.Empty(found.Versions);
        return [.. found.Skipped.Select(each => each.Reason)];
    }

    private protected static DatabaseSession Opened(SessionResult result) =>
        Assert.IsType<SessionResult.Opened>(result).Session;

    /// <summary>Tells whether the only recovery file opens with a password.</summary>
    private protected async Task<bool> OpensAsync(string password)
    {
        var result = await OpenOrphanAsync(password);
        (result as SessionResult.Opened)?.Session.Dispose();
        return result is SessionResult.Opened;
    }

    /// <summary>Opens the only recovery file with a password.</summary>
    private protected async Task<SessionResult> OpenOrphanAsync(
        string password = Fixture.Password,
        DatabaseServices? services = null,
        bool usesNetwork = false
    )
    {
        using var text = new SecretText(password);
        return await UnsavedVersions
            .OpenAsync(
                services ?? Services,
                Assert.Single(Recovery.FindOrphans().Files),
                Store.Refer(Folder.File("unknown.kdbx"), Folder.Path),
                text,
                null,
                KeyDerivationLimits.Default,
                usesNetwork,
                Cancel
            )
            .Bounded();
    }

    /// <summary>
    /// Rings the short waits of a task until it ends. The time stands still, so that no limit of a lock comes
    /// near, however long the work takes that the lock waits for.
    /// </summary>
    private protected Task<T> RingAsync<T>(Task<T> task) =>
        RingAsync(task, () => Clock.RingUpTo(TimeSpan.FromMilliseconds(100)));

    /// <summary>The same for a task that gives up after a time: it passes by each wait.</summary>
    private protected Task<T> PassAsync<T>(Task<T> task) =>
        RingAsync(task, () => Clock.Advance(Clock.UntilNext));

    private async Task<T> RingAsync<T>(Task<T> task, Action ring)
    {
        while (!task.IsCompleted)
        {
            await Wait.Until(() => Clock.Waiting > 0 || task.IsCompleted);
            if (!task.IsCompleted)
            {
                ring();
            }
            // Without a pause it takes a whole thread while the work it waits for goes on.
            await Task.Delay(1);
        }
        return await task;
    }

    private protected static bool IsCleared(DerivedKey key)
    {
        try
        {
            return key.Key.Span.IsEmpty;
        }
        catch (ObjectDisposedException)
        {
            // What a cleared key answers.
            return true;
        }
    }

    /// <summary>The services with other calls of the system, for the database and the recovery files.</summary>
    private protected DatabaseServices With(OsTraits os, ILogger? log = null)
    {
        log ??= NullLogger.Instance;
        return new DatabaseServices(
            Reader,
            Writer,
            new LocalStore(
                new DatabaseBackups(new BackupSettings(Folder.File("data"), 5, false), os, log),
                os,
                log
            )
        )
        {
            Recovery = new RecoveryFolder(Recovery.Settings, os, log) { Clock = Clock },
        };
    }

    /// <summary>Puts a file of a session that was killed into the folder.</summary>
    /// <param name="digit">Makes the name.</param>
    /// <param name="from">What it holds.</param>
    private protected string Orphan(char digit, string from)
    {
        Directory.CreateDirectory(RecoveryPath);
        var path = Path.Combine(RecoveryPath, $"{new string(digit, 32)}.kdbx");
        File.Copy(from, path);
        return path;
    }

    private string[] Found(string pattern) =>
        Directory.Exists(RecoveryPath) ? Directory.GetFiles(RecoveryPath, pattern) : [];
}
