namespace QKeyhold.Kdbx.Model;

/// <summary>An entry or an earlier version of one. A property is null when the file does not have it.</summary>
public sealed class KdbxEntry : KdbxNode
{
    /// <summary>The identity of the entry, which its history shares.</summary>
    public Guid? Id { get; internal set; }

    /// <summary>The number of a standard icon.</summary>
    public int? Icon { get; internal set; }

    /// <summary>A custom icon, which counts before <see cref="Icon"/>.</summary>
    public Guid? CustomIcon { get; internal set; }

    /// <summary>The text color as <c>#RRGGBB</c>, or empty.</summary>
    public string? ForegroundColor { get; internal set; }

    /// <summary>The background color as <c>#RRGGBB</c>, or empty.</summary>
    public string? BackgroundColor { get; internal set; }

    /// <summary>What opens in place of the URL. Untrusted: it can name a program.</summary>
    public string? OverrideUrl { get; internal set; }

    /// <summary>Whether the quality of the password is judged.</summary>
    public bool? QualityCheck { get; internal set; }

    /// <summary>The tags as written: KeePass separates them by semicolon, KeePassXC by comma.</summary>
    public string? Tags { get; internal set; }

    /// <summary>The group the entry was in before.</summary>
    public Guid? PreviousParentGroup { get; internal set; }

    /// <summary>The times.</summary>
    public KdbxTimes? Times { get; internal set; }

    /// <summary>The fields in the order of the file, the standard ones included.</summary>
    public IReadOnlyList<KdbxField> Fields => FieldList;

    internal List<KdbxField> FieldList { get; } = [];

    /// <summary>The attachments in the order of the file.</summary>
    public IReadOnlyList<KdbxAttachment> Attachments => AttachmentList;

    internal List<KdbxAttachment> AttachmentList { get; } = [];

    /// <summary>The auto-type settings.</summary>
    public KdbxAutoType? AutoType { get; internal set; }

    /// <summary>Data of other programs.</summary>
    public KdbxList<KdbxCustomData>? CustomData { get; internal set; }

    /// <summary>Earlier versions, the oldest first.</summary>
    public KdbxList<KdbxEntry>? History { get; internal set; }

    /// <summary>
    /// This entry and all its versions, those inside a version included: no client writes them, but a
    /// file can have them.
    /// </summary>
    internal IEnumerable<KdbxEntry> WithVersions()
    {
        var open = new Stack<KdbxEntry>([this]);
        while (open.TryPop(out var entry))
        {
            yield return entry;
            for (var i = (entry.History?.ItemList.Count ?? 0) - 1; i >= 0; i--)
            {
                open.Push(entry.History!.ItemList[i]);
            }
        }
    }
}

/// <summary>A field of an entry.</summary>
public sealed class KdbxField : KdbxNode
{
    /// <summary>The name: <c>Title</c>, <c>UserName</c>, <c>Password</c>, <c>URL</c>, <c>Notes</c> or any other.</summary>
    public string? Key { get; internal set; }

    /// <summary>The value.</summary>
    public SecretValue? Value { get; internal set; }
}

/// <summary>An attachment of an entry.</summary>
public sealed class KdbxAttachment : KdbxNode
{
    /// <summary>The file name, untrusted.</summary>
    public string? Name { get; internal set; }

    /// <summary>The number in the file that led to <see cref="Content"/>; null for content in place.</summary>
    public int? Reference { get; internal set; }

    /// <summary>The content, shared by attachments with the same reference; null when it is missing.</summary>
    public SecretValue? Content { get; internal set; }
}

/// <summary>The auto-type settings of an entry.</summary>
public sealed class KdbxAutoType : KdbxNode
{
    /// <summary>Whether auto-type is on.</summary>
    public bool? Enabled { get; internal set; }

    /// <summary>1 for two-channel obfuscation, else 0.</summary>
    public int? Obfuscation { get; internal set; }

    /// <summary>The sequence of windows without their own.</summary>
    public string? DefaultSequence { get; internal set; }

    /// <summary>The sequences of windows, in the order of the file.</summary>
    public IReadOnlyList<KdbxAutoTypeWindow> Windows => WindowList;

    internal List<KdbxAutoTypeWindow> WindowList { get; } = [];
}

/// <summary>The auto-type sequence of a window.</summary>
public sealed class KdbxAutoTypeWindow : KdbxNode
{
    /// <summary>The title of the window, a pattern.</summary>
    public string? Window { get; internal set; }

    /// <summary>The sequence; empty for the default one.</summary>
    public string? Sequence { get; internal set; }
}
