using QKeyhold.Core.Databases;
using QKeyhold.Core.Storage;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>What a look costs when somebody puts many or large files in its way.</summary>
public sealed class UnsavedLimitTests : RecoveryTest
{
    /// <summary>Anybody with access to a shared folder can put files beside a database.</summary>
    [Fact]
    public async Task A_planted_file_is_not_read_whole()
    {
        await CreateAsync();
        var otherPath = Folder.File("other.kdbx");
        await CreateAsync(otherPath);
        File.Move(otherPath, Folder.File(Kept));
        Age(Folder.File(Kept));
        Orphan('a', Folder.File(Kept));
        using var session = await OpenAsync();
        var opened = Reader.Opened;
        Reader.Before = () => throw new InvalidOperationException("Read whole.");

        Assert.Empty(await SkippedAsync(session));

        Assert.Equal(opened, Reader.Opened);
    }

    /// <summary>A copy of the start of the database fits its key, whoever made it.</summary>
    [Fact]
    public async Task The_number_of_files_that_one_look_reads_has_a_limit()
    {
        await CreateAsync();
        for (var i = 0; i <= UnsavedSearch.MostFiles; i++)
        {
            OrphanOf($"{i:x32}");
        }
        using var session = await OpenAsync();
        // Reads nothing whole, for the sake of the time.
        Reader.Before = () => new OpenResult.Refused(DatabaseError.DamagedContent);

        var reasons = await SkippedAsync(session);

        Assert.Equal(UnsavedSearch.MostFiles, reasons.Count(each => each == SkipReason.Damaged));
        Assert.Equal(1, reasons.Count(each => each == SkipReason.TooMany));
    }

    /// <summary>A file that says to be large takes no space where the drive leaves out the zeros.</summary>
    [Fact]
    public async Task The_bytes_that_one_look_reads_have_a_limit()
    {
        await CreateAsync();
        var big = Folder.File(Kept);
        File.Copy(FilePath, big);
        using (var file = File.OpenWrite(big))
        {
            file.SetLength(UnsavedSearch.MostBytes + 1);
        }
        Age(big);
        using var session = await OpenAsync();
        Reader.Before = () => throw new InvalidOperationException("Read whole.");

        Assert.Equal([SkipReason.TooMany], await SkippedAsync(session));
    }

    /// <summary>A large file of another session is not read, so what the user can have is offered.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_large_file_of_another_session_leaves_room(bool isReleased)
    {
        await CreateAsync();
        using var owner = await EditAsync(titles: "one");
        var held = Files()[0];
        File.Copy(held, Folder.File(Kept));
        Age(Folder.File(Kept));
        using (var file = File.OpenWrite(held))
        {
            file.SetLength(isReleased ? UnsavedSearch.MostBytes * 3 / 4 : UnsavedSearch.MostBytes);
        }
        using var session = await OpenAsync();
        if (isReleased)
        {
            // Read twice, it counts once.
            Reader.BeforeFits = () =>
            {
                Reader.BeforeFits = null;
                owner.Dispose();
            };
            Reader.Before = () => new OpenResult.Refused(DatabaseError.DamagedContent);
        }

        using var found = await RingAsync(UnsavedVersions.FindAsync(session, Cancel));

        Assert.Equal(isReleased ? 0 : 1, found.Versions.Count);
        Assert.DoesNotContain(found.Skipped, each => each.Reason == SkipReason.TooMany);
    }

    /// <summary>Those of other databases cost a start each, and somebody can put thousands there.</summary>
    [Fact]
    public async Task The_number_of_starts_that_one_look_reads_has_a_limit()
    {
        await CreateAsync();
        var otherPath = Folder.File("other.kdbx");
        await CreateAsync(otherPath);
        using var owner = await EditAsync(titles: "one");
        for (var i = 0; i <= UnsavedSearch.MostStarts; i++)
        {
            File.Copy(otherPath, Path.Combine(RecoveryPath, $"{i:x32}.kdbx"));
        }
        using var session = await OpenAsync();
        var starts = 0;
        Reader.BeforeFits = () => starts++;

        var reasons = await SkippedAsync(session);

        // One more for the other session, which is told all the same.
        Assert.Equal(UnsavedSearch.MostStarts + 1, starts);
        Assert.Equal([SkipReason.TooMany, SkipReason.OtherSession], reasons);
    }

    private void OrphanOf(string id)
    {
        Directory.CreateDirectory(RecoveryPath);
        File.Copy(FilePath, Path.Combine(RecoveryPath, $"{id}.kdbx"));
    }

    private static void Age(string path) =>
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-1));
}
