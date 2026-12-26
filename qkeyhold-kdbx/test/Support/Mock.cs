using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>New databases with mock content.</summary>
internal static class Mock
{
    internal static NewDatabase Settings { get; } =
        new()
        {
            Header = new DatabaseHeader(
                4,
                0,
                DatabaseCipher.Aes256,
                true,
                new KeyDerivationCost(KeyDerivationFunction.AesKdf, 1, 0, 1)
            ),
            Name = "Mock",
            RootGroupName = "Root",
            HistoryMaxItems = 10,
            HistoryMaxSize = 1000,
            HasRecycleBin = true,
        };

    internal static KdbxDatabase New() =>
        Assert.IsType<KdbxDatabase>(Engine.Writer().Create(Settings));

    /// <summary>A new database whose edits count against other limits.</summary>
    internal static KdbxDatabase New(KdbxLimits limits) =>
        Assert.IsType<KdbxDatabase>(Writer(limits).Create(Settings));

    internal static KdbxWriter Writer(KdbxLimits limits) => Engine.Writer(limits);

    internal static KdbxEditor Editor(KdbxDatabase database, MockClock? clock = null) =>
        new(database, clock ?? new MockClock());

    internal static KdbxEntry Entry(
        KdbxEditor editor,
        KdbxGroup group,
        params (string Name, string Value, bool IsProtected)[] fields
    ) => editor.AddEntry(group, draft =>
        {
            foreach (var (name, value, isProtected) in fields)
            {
                Set(draft, name, value, isProtected);
            }
        });

    internal static bool Set(
        KdbxEditor editor,
        KdbxEntry entry,
        string name,
        string value,
        bool isProtected = false
    ) => editor.Change(entry, draft => Set(draft, name, value, isProtected));

    internal static void Set(EntryDraft draft, string name, string value, bool isProtected = false)
    {
        using var text = new SecretText(value);
        draft.SetField(name, text, isProtected);
    }

    internal static bool Attach(KdbxEditor editor, KdbxEntry entry, string name, byte[] content) =>
        editor.Change(entry, draft =>
        {
            using var bytes = new SecretBytes(content);
            draft.SetAttachment(name, bytes, isProtected: false);
        });
}

/// <summary>A clock that stands still until a test moves it.</summary>
internal sealed class MockClock : TimeProvider
{
    /// <summary>With a part of a second, which the format does not store.</summary>
    internal DateTimeOffset Now { get; set; } = new(2025, 1, 2, 3, 4, 5, 678, TimeSpan.Zero);

    /// <summary>The time as the model has it.</summary>
    internal DateTime Seconds => Now.UtcDateTime.AddMilliseconds(-Now.Millisecond);

    public override DateTimeOffset GetUtcNow() => Now;
}
