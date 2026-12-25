using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Unicode;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Editing;

/// <summary>
/// New content while an edit runs. It is a copy that the model takes when the function has returned. A
/// use after that throws <see cref="InvalidOperationException"/>.
/// </summary>
public abstract class Draft
{
    private readonly DateTime _now;
    private bool _isClosed;

    private protected Draft(KdbxDatabase database, DateTime now) =>
        (Database, _now) = (database, now);

    /// <summary>Whether a property got another value.</summary>
    internal bool IsChanged { get; private protected set; }

    /// <summary>The database the draft belongs to.</summary>
    private protected KdbxDatabase Database { get; }

    /// <summary>The custom data of the draft.</summary>
    private protected abstract KdbxList<KdbxCustomData>? CustomData { get; set; }

    /// <summary>
    /// Sets an item of the data of programs, or adds it behind the others. An item that is stored as a
    /// protected one stays so.
    /// </summary>
    /// <param name="name">The name; programs put their own in front.</param>
    /// <param name="value">The value; the caller keeps and disposes it.</param>
    public void SetCustomData(string name, SecretText value)
    {
        var item = CustomData?.ItemList.Find(each => each.Key == name);
        var isProtected = item?.Value?.IsProtected ?? false;
        using var bytes = new SecretBuffer();
        Encode(value, bytes, isProtected);
        if (item?.Value is { } old && IsSame(old, bytes.Memory))
        {
            return;
        }
        if (item is null)
        {
            Database.Pool.Budget.CheckObjects((CustomData?.ItemList.Count ?? 0) + 1);
            if (CustomData is null)
            {
                CustomData = new KdbxList<KdbxCustomData>();
                Database.Pool.Budget.Retain(ModelSize.Of(CustomData));
            }
            item = new KdbxCustomData { Key = CheckName(Database, name) };
            Database.Pool.Budget.Retain(ModelSize.Of(item));
            CustomData.ItemList.Add(item);
        }
        item.Value = Database.Pool.Take(bytes, isProtected);
        item.LastModificationTime = Time(item.LastModificationTime);
        IsChanged = true;
    }

    /// <summary>Removes an item of the data of programs.</summary>
    /// <param name="name">The name.</param>
    public void RemoveCustomData(string name)
    {
        var list = CustomData?.ItemList ?? [];
        list.Remove(Find(list, each => each.Key == name));
        IsChanged = true;
    }

    /// <summary>Ends the use of the draft.</summary>
    internal void Close() => _isClosed = true;

    /// <summary>Returns the content of the draft while it is open.</summary>
    private protected T Open<T>(T content) =>
        _isClosed ? throw new InvalidOperationException("The edit has ended.") : content;

    /// <summary>
    /// The time to note for a change of an icon or an item, which only KDBX 4.1 has: none where it would
    /// raise the version of the file.
    /// </summary>
    private protected DateTime? Time(DateTime? old) =>
        old is not null || Database.Header is { Major: 4, Minor: > 0 } ? _now : null;

    /// <summary>Checks a new text and notes whether it is another one.</summary>
    /// <param name="value">The new text; null takes the element out of the file.</param>
    /// <param name="old">The old text.</param>
    private protected string? Text(string? value, string? old)
    {
        if (value != old)
        {
            CheckText(Database, value ?? "");
            IsChanged = true;
        }
        return value;
    }

    /// <summary>Notes whether a value is another one.</summary>
    private protected T Other<T>(T value, T old)
    {
        IsChanged |= !EqualityComparer<T>.Default.Equals(value, old);
        return value;
    }

    /// <summary>Encodes a value as UTF-8 without changing a character.</summary>
    private protected static void Encode(SecretText value, SecretBuffer target, bool isProtected)
    {
        // The text of a protected value is encoded, so it can hold any character.
        if (!isProtected && !KdbxEditor.IsStorable(value.Span))
        {
            throw new EditException(EditError.InvalidText);
        }
        var status = Utf8.FromUtf16(
            value.Span,
            target.GetSpan(checked(3 * value.Span.Length)),
            out _,
            out var length,
            replaceInvalidSequences: false
        );
        if (status != OperationStatus.Done)
        {
            throw new EditException(EditError.InvalidText);
        }
        target.Advance(length);
    }

    /// <summary>Checks a text the format stores unprotected, and counts its memory.</summary>
    internal static void CheckText(KdbxDatabase database, string text)
    {
        if (!KdbxEditor.IsStorable(text))
        {
            throw new EditException(EditError.InvalidText);
        }
        // The limit of the reader for a text that becomes a string.
        if (Encoding.UTF8.GetByteCount(text) > database.Pool.Budget.TextBytes)
        {
            throw new EditException(EditError.TooLarge);
        }
        database.Pool.Budget.Retain(ModelSize.Of(text));
    }

    /// <summary>Checks a name, which cannot be empty.</summary>
    internal static string CheckName(KdbxDatabase database, string name)
    {
        if (name.Length == 0)
        {
            throw new EditException(EditError.InvalidText);
        }
        CheckText(database, name);
        return name;
    }

    /// <summary>Compares a value with new bytes, without a hint in the time it takes.</summary>
    private protected static bool IsSame(SecretValue value, ReadOnlyMemory<byte> bytes) =>
        value.Length == bytes.Length
        && value.Read(old => CryptographicOperations.FixedTimeEquals(old, bytes.Span));

    private protected static T Find<T>(List<T> list, Predicate<T> match)
        where T : class => list.Find(match) ?? throw new EditException(EditError.NotFound);
}
