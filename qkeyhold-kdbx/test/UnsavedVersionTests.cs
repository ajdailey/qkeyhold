using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>What an unlock finds, and what it deletes without a question.</summary>
public sealed class UnsavedVersionTests : RecoveryTest
{
    private const string Shown = "qkeyhold-unsaved-0123456789abcdef.kdbx";
    private const string Hidden = "~qkeyhold-unsaved-0123456789abcdef.tmp";

    /// <summary>Its edits are in the database, so the question would be of no use.</summary>
    [Fact]
    public async Task A_recovery_file_with_the_content_of_the_database_goes()
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        var file = Assert.Single(Files());
        var bytes = File.ReadAllBytes(file);
        using (var session = await OpenAsync())
        {
            using var version = await OneAsync(session);
            using var recovered = Opened(await UnsavedVersions.OpenAsync(session, version, Cancel));
            await recovered.SaveAsync(false, Cancel);
        }
        // As after a power failure right after the save.
        File.WriteAllBytes(file, bytes);

        using var next = await OpenAsync();
        Assert.Empty(await SkippedAsync(next));

        Assert.Empty(Everything());
        Assert.Equal(["one"], Titles(next));
    }

    /// <summary>The file of the database has another content than the one compared.</summary>
    [Fact]
    public async Task Nothing_goes_when_the_database_was_replaced()
    {
        await CreateAsync();
        var before = File.ReadAllBytes(FilePath);
        (await EditAsync(titles: "one")).Dispose();
        using (var first = await OpenAsync())
        {
            using var version = await OneAsync(first);
            using var recovered = Opened(await UnsavedVersions.OpenAsync(first, version, Cancel));
            // The orphan has the same content as the session from here on.
            var bytes = File.ReadAllBytes(Assert.Single(Files()));
            await recovered.SaveAsync(false, Cancel);
            File.WriteAllBytes(Path.Combine(RecoveryPath, $"{new string('a', 32)}.kdbx"), bytes);
        }
        using var session = await OpenAsync();
        File.WriteAllBytes(FilePath, before);

        using (await OneAsync(session)) { }

        Assert.Single(Files());
        Assert.IsType<VersionResult.Other>(await session.LookAsync(Cancel));
    }

    /// <summary>The content is the same as in memory, but no saved file has it.</summary>
    [Fact]
    public async Task Nothing_goes_while_the_session_has_edits()
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        using var session = await OpenAsync();
        using var version = await OneAsync(session);
        var copy = Path.Combine(RecoveryPath, $"{new string('a', 32)}.kdbx");
        File.Copy(Assert.Single(Files()), copy);
        using var recovered = Opened(await UnsavedVersions.OpenAsync(session, version, Cancel));

        using (await OneAsync(recovered)) { }

        Assert.True(File.Exists(copy));
    }

    /// <summary>
    /// Another program saved the file and dropped the note, or it names a place of another system. Its edits
    /// are whole, but nobody knows which version they belong to.
    /// </summary>
    [Fact]
    public async Task A_recovery_file_without_its_place_opens_and_always_asks_before_a_save()
    {
        await CreateAsync();
        var before = File.ReadAllBytes(FilePath);
        using var session = await OpenAsync();
        AddEntry(session, "one");
        await session.SaveAsync(false, Cancel);
        Directory.CreateDirectory(RecoveryPath);
        var path = Path.Combine(RecoveryPath, $"{new string('a', 32)}.kdbx");
        File.WriteAllBytes(path, before);

        using var version = await OneAsync(session);

        Assert.Null(version.Source);
        Assert.False(version.IsBasedOnPresent);
        using var recovered = Opened(await UnsavedVersions.OpenAsync(session, version, Cancel));
        Assert.Empty(Titles(recovered));
        Assert.Equal(new SaveResult.Changed(false), await recovered.SaveAsync(false, Cancel));
        // The next recovery file still has no version.
        AddEntry(recovered, "more");
        Assert.Equal(RecoveryResult.Written, recovered.WriteRecovery(Cancel));
        recovered.Dispose();
        session.Dispose();
        using var password = new SecretText(Fixture.Password);
        var elsewhere = Store.Refer(Folder.File("elsewhere.kdbx"), Folder.Path);
        using var alone = Opened(
            await UnsavedVersions.OpenAsync(
                Services,
                Assert.Single(Recovery.FindOrphans().Files),
                elsewhere,
                password,
                null,
                KeyDerivationLimits.Default,
                false,
                Cancel
            )
        );
        Assert.Equal(["more"], Titles(alone));
        Assert.Equal("elsewhere.kdbx", alone.Reference.Name);
        Assert.Equal(new SaveResult.Changed(true), await alone.SaveAsync(false, Cancel));
    }

    /// <summary>It can be a file of another database, or of this one before a change of its key.</summary>
    [Fact]
    public async Task A_file_of_another_key_stays_and_is_not_reported()
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        using (var other = new SecretText(Other))
        {
            using var session = await OpenAsync();
            await session.ChangeKeyAsync(other, null, null, false, Cancel);
        }
        KeepBeside(Shown, Files()[0]);

        Assert.Empty(await FindAsync(Other));

        Assert.Single(Files());
        Assert.True(File.Exists(Folder.File(Shown)));
        // By itself it opens with its own password.
        Assert.False(await OpensAsync(Other));
        Assert.True(await OpensAsync(Fixture.Password));
    }

    [Fact]
    public async Task A_recovery_file_opens_by_itself_when_the_database_is_gone()
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        File.Delete(FilePath);
        using var password = new SecretText(Fixture.Password);
        var files = Recovery.FindOrphans().Files;

        using var session = Opened(
            await UnsavedVersions.OpenAsync(
                Services,
                Assert.Single(files),
                Store.Refer(Folder.File("elsewhere.kdbx"), Folder.Path),
                password,
                null,
                KeyDerivationLimits.Default,
                false,
                Cancel
            )
        );

        Assert.Equal("mock.kdbx", session.Reference.Name);
        Assert.Equal(["one"], Titles(session));
        Assert.Equal(new SaveResult.Changed(true), await session.SaveAsync(false, Cancel));
    }

    /// <summary>The edits belong to a state that another save replaced.</summary>
    [Fact]
    public async Task Edits_to_an_earlier_version_ask_before_they_replace_the_database()
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        using (var other = await OpenAsync())
        {
            AddEntry(other, "other");
            await other.SaveAsync(false, Cancel);
        }
        using var session = await OpenAsync();

        using var version = await OneAsync(session);
        using var recovered = Opened(await UnsavedVersions.OpenAsync(session, version, Cancel));

        Assert.False(version.IsBasedOnPresent);
        Assert.Equal(new SaveResult.Changed(false), await recovered.SaveAsync(false, Cancel));
        Assert.Single(Files());
    }

    /// <summary>The user answers later, and the session has saved since: that save must not be replaced.</summary>
    [Fact]
    public async Task A_save_between_the_look_and_the_answer_is_not_replaced()
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        using var session = await OpenAsync();
        using var version = await OneAsync(session);
        Assert.True(version.IsBasedOnPresent);
        AddEntry(session, "meanwhile");
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));

        using var recovered = Opened(await UnsavedVersions.OpenAsync(session, version, Cancel));

        Assert.Equal(new SaveResult.Changed(false), await recovered.SaveAsync(false, Cancel));
        using var present = await OpenAsync();
        Assert.Equal(["meanwhile"], Titles(present));
    }

    [Fact]
    public async Task Later_means_that_the_next_unlock_finds_it_and_a_deleted_one_is_gone()
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        KeepBeside(Shown, Files()[0]);
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(
                [
                    ["one"],
                    ["one"],
                ],
                await FindAsync()
            );
        }

        using var session = await OpenAsync();
        foreach (var version in (await UnsavedVersions.FindAsync(session, Cancel)).Versions)
        {
            Assert.True(await UnsavedVersions.DeleteAsync(session, version, Cancel));
        }

        Assert.Empty(Everything());
        Assert.False(File.Exists(Folder.File(Shown)));
        Assert.True(File.Exists(FilePath));
    }

    /// <summary>Both names a save gives such a file.</summary>
    [Theory]
    [InlineData(Shown)]
    [InlineData(Hidden)]
    public async Task A_kept_file_with_the_content_of_the_database_goes(string name)
    {
        await CreateAsync();
        KeepBeside(name, FilePath);

        Assert.Empty(await FindAsync());

        Assert.False(File.Exists(Folder.File(name)));
        Assert.True(File.Exists(FilePath));
    }

    [Theory]
    [InlineData(Shown)]
    [InlineData(Hidden)]
    public async Task A_kept_file_with_other_content_opens_and_asks_before_a_save(string name)
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        KeepBeside(name, Files()[0]);
        File.Delete(Files()[0]);
        using var session = await OpenAsync();

        using var version = await OneAsync(session);
        Assert.False(version.IsRecovery);
        using var opened = Opened(await UnsavedVersions.OpenAsync(session, version, Cancel));

        Assert.Equal(["one"], Titles(opened));
        Assert.Equal(new SaveResult.Changed(false), await opened.SaveAsync(false, Cancel));
        Assert.True(File.Exists(Folder.File(name)));
    }

    /// <summary>Puts a file beside the database as a save an hour ago would have left it.</summary>
    private void KeepBeside(string name, string from)
    {
        File.Copy(from, Folder.File(name));
        File.SetLastWriteTimeUtc(Folder.File(name), DateTime.UtcNow.AddHours(-1));
    }
}
