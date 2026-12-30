using System.Collections;
using System.Text;
using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>The copy of a database that is written while the original is edited.</summary>
public sealed class SnapshotTests
{
    private const string Unknown = "<Mock a=\"1\">text<Inner/></Mock>";

    private static readonly byte[] _note = "mock note \u00e9\n<&>"u8.ToArray();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary><c>ModelComparisonTests</c> shows that the document has a value for every property.</summary>
    [Fact]
    public void A_file_of_the_copy_has_everything_and_gives_the_note_back()
    {
        using var database = MockDocument.Open(FullDocument.File(Unknown).Plus(77, [1, 2]));
        using var copy = Copy(database);

        using var again = Saved.Reopened(copy);

        Assert.Single(ModelComparison.Differences(database, again));
        Assert.False(ModelComparison.IsSame(database, again));
        Assert.Equal(_note, Take(again));
        Assert.Empty(ModelComparison.Differences(database, again));
        Assert.Null(again.TakeNote());
        // The original never had it.
        Assert.Null(database.TakeNote());
    }

    /// <summary>Whether there is a list of custom data makes a difference to the comparison of a save.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Custom_data_is_as_before_once_the_note_is_out(bool hasList)
    {
        using var database = Mock.New();
        database.Meta.CustomData = hasList ? new() : null;
        using var copy = Copy(database);

        using var again = Saved.Reopened(copy);

        Assert.Equal(_note, Take(again));
        Assert.Equal(hasList, again.Meta.CustomData is not null);
        Assert.Empty(ModelComparison.Differences(database, again));
    }

    /// <summary>A save of what was recovered keeps the version, and asks before it converts KDBX 3.1.</summary>
    [Theory]
    [InlineData(3, 1)]
    [InlineData(4, 0)]
    [InlineData(4, 1)]
    public void The_file_is_newer_and_the_recovered_database_has_the_old_version(
        int major,
        int minor
    )
    {
        using var database = Mock.New();
        database.MarkSaved(database.Header with { Major = major, Minor = minor });
        using var copy = Copy(database);

        using var again = Saved.Reopened(copy);

        Assert.Equal((4, 1), (again.Header.Major, again.Header.Minor));
        Take(again);
        Assert.Equal(database.Header, again.Header);
    }

    /// <summary>Nothing that an edit changes is shared.</summary>
    [Fact]
    public void The_copy_has_objects_of_its_own()
    {
        using var database = MockDocument.Open(FullDocument.File(Unknown));
        using var copy = Copy(database);

        var originals = Nodes(database);

        Assert.True(originals.Count > 20);
        Assert.DoesNotContain(Nodes(copy), originals.Contains);
    }

    [Fact]
    public void An_edit_changes_the_original_only_and_the_copy_has_its_revision()
    {
        using var database = Mock.New();
        var editor = Mock.Editor(database);
        var entry = Mock.Entry(editor, database.Root.Group, ("Title", "before", false));
        using var copy = Copy(database);
        var revision = database.Revision;

        Mock.Set(editor, entry, "Title", "after");
        Mock.Entry(editor, database.Root.Group, ("Title", "new", false));

        Assert.Equal(revision, copy.Revision);
        Assert.NotEqual(revision, database.Revision);
        var kept = Assert.Single(copy.Root.Group.Entries);
        Assert.Equal("before", MockContent.Field(kept, "Title").Text());
        Assert.Null(kept.History);
    }

    [Fact]
    public void The_dispose_of_one_ends_the_other_only_with_the_original()
    {
        using var database = Mock.New();
        Mock.Entry(Mock.Editor(database), database.Root.Group, ("Title", "mock", false));
        using var copy = Copy(database);
        var second = Copy(database);
        second.Dispose();
        Assert.Equal("mock", MockContent.Field(database.Root.Group.Entries[0], "Title").Text());

        database.Dispose();

        using var key = Saved.Key();
        using var target = new MemoryStream();
        Assert.Equal(
            new WriteResult.Refused(WriteError.Closed),
            Engine.Writer().Write(copy, target, key, true, Cancel)
        );
    }

    /// <summary>The write of a save reads only. An edit is halfway when it is asked.</summary>
    [Fact]
    public void There_is_a_copy_during_a_save_and_none_during_an_edit()
    {
        using var database = Mock.New();
        using (database.Hold())
        using (database.Use())
        {
            using var copy = Copy(database);
            Assert.Throws<InvalidOperationException>(() => database.TakeNote());
        }

        using (database.UseForEdit())
        {
            Assert.Null(database.Snapshot(_note));
        }
        Copy(database).Dispose();
    }

    /// <summary>Another program can have saved a recovery file as an ordinary database.</summary>
    [Fact]
    public void A_note_of_another_recovery_is_replaced()
    {
        using var database = Mock.New();
        using var first = Copy(database, "first"u8);
        using var opened = Saved.Reopened(first);
        using var second = Copy(opened, "second"u8);

        using var again = Saved.Reopened(second);

        Assert.Equal("second"u8, Take(again));
        Assert.Null(again.TakeNote());
    }

    [Theory]
    [InlineData("")]
    [InlineData("14")]
    [InlineData("x40mock")]
    [InlineData("150mock")]
    [InlineData("14xmock")]
    public void An_item_that_is_no_note_stays(string text)
    {
        using var database = Mock.New();
        using var copy = Copy(database);
        var item = copy.Meta.CustomData!.ItemList.Single();
        using var buffer = new Kdbx.IO.SecretBuffer();
        Encoding.UTF8.GetBytes(text).CopyTo(buffer.GetSpan(16));
        buffer.Advance(text.Length);
        item.Value = database.Pool.Take(buffer, isProtected: false);

        Assert.Null(copy.TakeNote());

        Assert.Same(item, copy.Meta.CustomData.ItemList.Single());
    }

    private static KdbxDatabase Copy(KdbxDatabase database) => Copy(database, _note);

    private static KdbxDatabase Copy(KdbxDatabase database, ReadOnlySpan<byte> note) =>
        Assert.IsType<KdbxDatabase>(database.Snapshot(note));

    private static byte[] Take(KdbxDatabase database)
    {
        using var note = database.TakeNote();
        Assert.NotNull(note);
        return note.Span.ToArray();
    }

    /// <summary>Every object of the model that can change, found by its properties.</summary>
    private static HashSet<object> Nodes(KdbxDatabase database)
    {
        var found = new HashSet<object>(ReferenceEqualityComparer.Instance);
        Add(database);
        return found;

        void Add(object? value)
        {
            // Numbers and unknown elements never change; nothing changes the header either.
            if (value is IList list and not Array)
            {
                foreach (var item in list)
                {
                    Add(item);
                }
            }
            if (value is KdbxNode && found.Add(value))
            {
                foreach (var property in ModelComparison.Properties(value.GetType()))
                {
                    Add(property.GetValue(value));
                }
            }
        }
    }

    /// <summary>The path of the database is in it, and nothing else ends its memory.</summary>
    [Fact]
    public void The_dispose_of_the_copy_clears_the_note()
    {
        using var database = Mock.New();
        KdbxCustomData item;
        using (var copy = Copy(database))
        {
            item = copy.Meta.CustomData!.ItemList[^1];
            Assert.NotEqual(0, item.Value!.Read(static bytes => bytes.Length));
        }

        Assert.Throws<ObjectDisposedException>(() => item.Value.Read(static bytes => bytes.Length));
    }

    /// <summary>What a save would lose is lost in a recovery file too.</summary>
    [Fact]
    public void The_copy_of_a_database_for_reading_only_is_one()
    {
        using var database = new KdbxDatabase(Mock.New().Pool)
        {
            FileHeader = Mock.New().FileHeader,
            InnerCipher = InnerCipherKind.ChaCha20,
            Attachments = new Dictionary<int, SecretValue>(),
            Meta = new KdbxMeta(),
            Root = new KdbxRoot { Group = new KdbxGroup() },
            ReadOnlyReasons = [ReadOnlyReason.UnknownContent],
        };

        using var copy = Copy(database);

        Assert.Equal([ReadOnlyReason.UnknownContent], copy.ReadOnlyReasons);
    }

    /// <summary>For the end of a session; what runs goes on.</summary>
    [Fact]
    public void A_frozen_database_takes_no_edit_and_is_still_copied()
    {
        using var database = Mock.New();
        using (database.UseForEdit())
        {
            database.Freeze();
            database.NoteEdit();
        }

        Assert.Throws<InvalidOperationException>(() => database.UseForEdit());

        using var copy = Copy(database);
        Assert.Equal(1, copy.Revision);
        using (database.Hold()) { }
        database.Use().Dispose();
        Assert.Throws<InvalidOperationException>(() => database.UseForEdit());
    }
}
