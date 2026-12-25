using QKeyhold.Core.Security;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Editing;

/// <summary>
/// The new content of an entry while <see cref="KdbxEditor.Change(KdbxEntry, Action{EntryDraft})"/>
/// runs. The entry changes after the function has returned, and stays as it was when it throws.
/// </summary>
public sealed class EntryDraft : ItemDraft
{
    private readonly KdbxEntry _entry;

    internal EntryDraft(KdbxDatabase database, KdbxEntry entry, DateTime now)
        : base(database, now) => _entry = entry;

    /// <summary>The number of a standard icon.</summary>
    public int? Icon
    {
        get => Entry.Icon;
        set => Entry.Icon = IconNumber(value, Entry.Icon);
    }

    /// <summary>A custom icon of the database, or null.</summary>
    public Guid? CustomIcon
    {
        get => Entry.CustomIcon;
        set => Entry.CustomIcon = IconId(value, Entry.CustomIcon);
    }

    /// <summary>The text color as <c>#RRGGBB</c>, or empty.</summary>
    public string? ForegroundColor
    {
        get => Entry.ForegroundColor;
        set => Entry.ForegroundColor = Text(value, Entry.ForegroundColor);
    }

    /// <summary>The background color as <c>#RRGGBB</c>, or empty.</summary>
    public string? BackgroundColor
    {
        get => Entry.BackgroundColor;
        set => Entry.BackgroundColor = Text(value, Entry.BackgroundColor);
    }

    /// <summary>What opens in place of the URL.</summary>
    public string? OverrideUrl
    {
        get => Entry.OverrideUrl;
        set => Entry.OverrideUrl = Text(value, Entry.OverrideUrl);
    }

    /// <summary>The tags, separated by semicolons.</summary>
    public string? Tags
    {
        get => Entry.Tags;
        set => Entry.Tags = Text(value, Entry.Tags);
    }

    /// <summary>Whether the quality of the password is judged. False needs KDBX 4.1.</summary>
    public bool? QualityCheck
    {
        get => Entry.QualityCheck;
        set => Entry.QualityCheck = Other(value, Entry.QualityCheck);
    }

    /// <summary>Whether auto-type is on.</summary>
    public bool? AutoTypeEnabled
    {
        get => Entry.AutoType?.Enabled;
        set => AutoType.Enabled = Other(value, Entry.AutoType?.Enabled);
    }

    /// <summary>The auto-type sequence of windows without their own.</summary>
    public string? AutoTypeSequence
    {
        get => Entry.AutoType?.DefaultSequence;
        set => AutoType.DefaultSequence = Text(value, Entry.AutoType?.DefaultSequence);
    }

    private protected override KdbxTimes Times => Entry.Times ??= new KdbxTimes();

    private protected override KdbxList<KdbxCustomData>? CustomData
    {
        get => Entry.CustomData;
        set => Entry.CustomData = value;
    }

    private KdbxEntry Entry => Open(_entry);

    private KdbxAutoType AutoType => Entry.AutoType ??= new KdbxAutoType();

    /// <summary>Sets a field, or adds it behind the others.</summary>
    /// <param name="name">The name.</param>
    /// <param name="value">The value; the caller keeps and disposes it.</param>
    /// <param name="isProtected">Whether it is stored as a protected one.</param>
    public void SetField(string name, SecretText value, bool isProtected)
    {
        using var bytes = new SecretBuffer();
        Encode(value, bytes, isProtected);
        var field = Entry.FieldList.Find(each => each.Key == name);
        if (field?.Value is { } old && old.IsProtected == isProtected && IsSame(old, bytes.Memory))
        {
            return;
        }
        if (field is null)
        {
            field = new KdbxField { Key = CheckName(Database, name) };
            Database.Pool.Budget.Retain(ModelSize.Of(field));
            Entry.FieldList.Add(field);
        }
        field.Value = Database.Pool.Take(bytes, isProtected);
        IsChanged = true;
    }

    /// <summary>Gives a field another name, which no other field may have.</summary>
    /// <param name="name">The name.</param>
    /// <param name="newName">The new name.</param>
    public void RenameField(string name, string newName)
    {
        var field = Find(Entry.FieldList, each => each.Key == name);
        if (name != newName)
        {
            CheckFree(Entry.FieldList.Exists(each => each.Key == newName));
            field.Key = CheckName(Database, newName);
            IsChanged = true;
        }
    }

    /// <summary>Removes a field.</summary>
    /// <param name="name">The name.</param>
    public void RemoveField(string name)
    {
        Entry.FieldList.Remove(Find(Entry.FieldList, each => each.Key == name));
        IsChanged = true;
    }

    /// <summary>
    /// Sets an attachment, or adds it behind the others. A content the database has already is not
    /// stored a second time.
    /// </summary>
    /// <param name="name">The file name.</param>
    /// <param name="content">The content; the caller keeps and disposes it.</param>
    /// <param name="isProtected">Whether other programs should protect it in memory.</param>
    public void SetAttachment(string name, SecretBytes content, bool isProtected)
    {
        using var bytes = new SecretBuffer();
        content.Span.CopyTo(bytes.GetSpan(content.Length));
        bytes.Advance(content.Length);
        var shared = Contents()
            .FirstOrDefault(each => each.IsProtected == isProtected && IsSame(each, bytes.Memory));
        var attachment = Entry.AttachmentList.Find(each => each.Name == name);
        if (attachment is not null && shared is not null && attachment.Content == shared)
        {
            return;
        }
        if (attachment is null)
        {
            attachment = new KdbxAttachment { Name = CheckName(Database, name) };
            Database.Pool.Budget.Retain(ModelSize.Of(attachment));
            Entry.AttachmentList.Add(attachment);
        }
        attachment.Reference = null;
        attachment.Content = shared ?? Database.Pool.Take(bytes, isProtected);
        IsChanged = true;
    }

    /// <summary>Gives an attachment another name, which no other of the entry may have.</summary>
    /// <param name="name">The name.</param>
    /// <param name="newName">The new name.</param>
    public void RenameAttachment(string name, string newName)
    {
        var attachment = Find(Entry.AttachmentList, each => each.Name == name);
        if (name != newName)
        {
            CheckFree(Entry.AttachmentList.Exists(each => each.Name == newName));
            attachment.Name = CheckName(Database, newName);
            IsChanged = true;
        }
    }

    /// <summary>Removes an attachment. Older versions of the entry keep theirs.</summary>
    /// <param name="name">The name.</param>
    public void RemoveAttachment(string name)
    {
        Entry.AttachmentList.Remove(Find(Entry.AttachmentList, each => each.Name == name));
        IsChanged = true;
    }

    /// <summary>Replaces the auto-type sequences of windows.</summary>
    /// <param name="windows">The title of each window, a pattern, and its sequence, empty for the default.</param>
    public void SetAutoTypeWindows(IEnumerable<(string Window, string Sequence)> windows)
    {
        (string Window, string Sequence)[] given = [.. windows];
        var list = AutoType.WindowList;
        if (list.Select(each => (each.Window ?? "", each.Sequence ?? "")).SequenceEqual(given))
        {
            return;
        }
        var old = Match(given, [.. list]);
        list.Clear();
        foreach (var ((window, sequence), same) in given.Zip(old))
        {
            CheckText(Database, window);
            CheckText(Database, sequence);
            var item = new KdbxAutoTypeWindow { Window = window, Sequence = sequence };
            if (same is not null)
            {
                item.ShareUnknown(same);
            }
            Database.Pool.Budget.Retain(ModelSize.Of(item));
            list.Add(item);
        }
        IsChanged = true;
    }

    /// <summary>
    /// Finds the old window of each new one, which keeps what other programs added to it: one with the
    /// same title and sequence, or else one with the same title. Each old window is used once.
    /// </summary>
    private static KdbxAutoTypeWindow?[] Match(
        (string Window, string Sequence)[] given,
        List<KdbxAutoTypeWindow> old
    )
    {
        var found = new KdbxAutoTypeWindow?[given.Length];
        foreach (var withSequence in (bool[])[true, false])
        {
            for (var i = 0; i < given.Length; i++)
            {
                var (window, sequence) = given[i];
                found[i] ??= old.Find(each =>
                    (each.Window ?? "") == window
                    && (!withSequence || (each.Sequence ?? "") == sequence)
                );
                if (found[i] is { } used)
                {
                    old.Remove(used);
                }
            }
        }
        return found;
    }

    /// <summary>The contents of every attachment of the database and of this draft.</summary>
    private IEnumerable<SecretValue> Contents() =>
        Database
            .Root.Group.AllVersions()
            .Append(Entry)
            .SelectMany(entry => entry.AttachmentList)
            .Select(attachment => attachment.Content)
            .OfType<SecretValue>();

    private static void CheckFree(bool isTaken)
    {
        if (isTaken)
        {
            throw new EditException(EditError.NameExists);
        }
    }
}
