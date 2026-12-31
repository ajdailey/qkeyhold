using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>
/// Feeds the content of entries and groups to a hash, in one form for all the forms that clients write it in.
/// </summary>
/// <remarks>
/// Left out are the times but the expiry, the count of uses, the place, the marks for protection, which
/// clients set by their own rules, and the times of custom data, which they drop.
/// </remarks>
internal sealed class ContentWriter : IDisposable
{
    private const int PartBytes = 1 << 14;

    /// <summary>The parts of an entry, in the order they go into its mark.</summary>
    internal static readonly MergeParts[] EntryParts =
    [
        MergeParts.Title,
        MergeParts.UserName,
        MergeParts.Password,
        MergeParts.Url,
        MergeParts.Notes,
        MergeParts.OtherFields,
        MergeParts.Attachments,
        MergeParts.Appearance,
        MergeParts.Tags,
        MergeParts.Expiry,
        MergeParts.Behavior,
        MergeParts.OtherData,
    ];

    /// <summary>Those of a group, but for its custom data.</summary>
    internal static readonly MergeParts[] GroupParts =
    [
        MergeParts.Title,
        MergeParts.Notes,
        MergeParts.Appearance,
        MergeParts.Tags,
        MergeParts.Expiry,
        MergeParts.Behavior,
    ];

    private readonly IncrementalHash _hash;
    private readonly IncrementalHash _contentHash;
    private readonly SecretBytes _part = new(PartBytes);
    private readonly SecretRead<int> _write;
    private readonly SecretRead<int> _writeContent;

    /// <summary>The digests of attachments: thousands of versions can share a large one.</summary>
    private readonly Dictionary<SecretValue, SecretBytes> _contents = [];
    private readonly CancellationToken _cancel;
    private int _held;

    /// <summary>Creates a writer.</summary>
    /// <param name="key">The key of the hash.</param>
    /// <param name="cancel">Asked for each part, as one entry can be very large.</param>
    internal ContentWriter(ReadOnlySpan<byte> key, CancellationToken cancel)
    {
        _cancel = cancel;
        _hash = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key);
        _contentHash = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key);
        _write = bytes =>
        {
            Write(bytes);
            return 0;
        };
        _writeContent = bytes =>
        {
            _contentHash.AppendData(bytes);
            return 0;
        };
    }

    /// <summary>Icons that the result does not have. What refers to one has none.</summary>
    internal IReadOnlySet<Guid> DeadIcons { get; set; } = new HashSet<Guid>(new IdComparer());

    /// <summary>Gives the digest of what was written and starts anew.</summary>
    internal void Finish(Span<byte> digest)
    {
        Flush();
        _hash.GetHashAndReset(digest);
    }

    public void Dispose()
    {
        foreach (var content in _contents.Values)
        {
            content.Dispose();
        }
        _part.Dispose();
        _hash.Dispose();
        _contentHash.Dispose();
    }

    /// <summary>The digest of an attachment, made once.</summary>
    internal ReadOnlySpan<byte> Content(SecretValue value)
    {
        if (!_contents.TryGetValue(value, out var digest))
        {
            value.Read(_writeContent);
            digest = new SecretBytes(HMACSHA256.HashSizeInBytes);
            _contentHash.GetHashAndReset(digest.Span);
            _contents.Add(value, digest);
        }
        return digest.Span;
    }

    /// <summary>The parts of an entry that can hold unknown elements, but for its history.</summary>
    internal static IEnumerable<KdbxNode> EntryNodes(KdbxEntry entry)
    {
        IEnumerable<KdbxNode?> nodes =
        [
            entry,
            entry.Times,
            .. entry.FieldList,
            .. entry.AttachmentList,
            entry.AutoType,
            .. entry.AutoType?.WindowList ?? [],
            entry.CustomData,
            .. entry.CustomData?.ItemList ?? [],
        ];
        return nodes.OfType<KdbxNode>();
    }

    internal void WriteWhole(KdbxEntry entry, bool hasHistory)
    {
        WriteKnown(entry, hasHistory);
        foreach (var node in EntryNodes(entry))
        {
            WriteUnknown(node);
        }
    }

    internal void WriteKnown(KdbxEntry entry, bool hasHistory)
    {
        foreach (var part in EntryParts)
        {
            Write(entry, part);
        }
        if (hasHistory && entry.History is { ItemList.Count: > 0 } history)
        {
            // As deep as the reader allows.
            foreach (var version in history.ItemList)
            {
                Write(MergeTime.Seconds(version.Times?.Modified)?.Ticks ?? 0);
                WriteWhole(version, hasHistory: true);
            }
        }
    }

    internal void WriteKnown(KdbxGroup group)
    {
        foreach (var part in GroupParts)
        {
            Write(group, part);
        }
    }

    internal void Write(KdbxEntry entry, MergeParts part)
    {
        switch (part)
        {
            case MergeParts.Title:
                WriteFields(entry, "Title");
                break;
            case MergeParts.UserName:
                WriteFields(entry, "UserName");
                break;
            case MergeParts.Password:
                WriteFields(entry, "Password");
                break;
            case MergeParts.Url:
                WriteFields(entry, "URL");
                break;
            case MergeParts.Notes:
                WriteFields(entry, "Notes");
                break;
            case MergeParts.OtherFields:
                WriteFields(entry, null);
                break;
            case MergeParts.Attachments:
                Write(entry.AttachmentList.Count);
                foreach (
                    var each in entry.AttachmentList.OrderBy(
                        each => each.Name,
                        StringComparer.Ordinal
                    )
                )
                {
                    Write(each.Name);
                    Write(each.Content is null ? [] : Content(each.Content));
                }
                break;
            case MergeParts.Appearance:
                WriteIcon(entry.Icon, entry.CustomIcon);
                WriteColor(entry.ForegroundColor);
                WriteColor(entry.BackgroundColor);
                break;
            case MergeParts.Tags:
                WriteTags(entry.Tags);
                break;
            case MergeParts.Expiry:
                WriteExpiry(entry.Times);
                break;
            case MergeParts.Behavior:
                Write(entry.OverrideUrl);
                Write(entry.QualityCheck == false ? 0 : 1);
                Write(entry.AutoType?.Enabled == false ? 0 : 1);
                Write(entry.AutoType?.Obfuscation ?? 0);
                Write(entry.AutoType?.DefaultSequence);
                Write(entry.AutoType?.WindowList.Count ?? 0);
                foreach (var window in entry.AutoType?.WindowList ?? [])
                {
                    Write(window.Window);
                    Write(window.Sequence);
                }
                break;
            default:
                foreach (
                    var item in (entry.CustomData?.ItemList ?? [])
                        .Where(item => item.Key != DataMerger.ClientTime)
                        .OrderBy(item => item.Key, StringComparer.Ordinal)
                )
                {
                    Write(1);
                    Write(item.Key);
                    Write(item.Value);
                }
                Write(0);
                break;
        }
    }

    internal void Write(KdbxGroup group, MergeParts part)
    {
        switch (part)
        {
            case MergeParts.Title:
                Write(group.Name);
                break;
            case MergeParts.Notes:
                Write(group.Notes);
                break;
            case MergeParts.Appearance:
                WriteIcon(group.Icon, group.CustomIcon);
                break;
            case MergeParts.Tags:
                WriteTags(group.Tags);
                break;
            case MergeParts.Expiry:
                WriteExpiry(group.Times);
                break;
            default:
                Write(group.DefaultAutoTypeSequence);
                Write((int)(group.EnableAutoType ?? KdbxInherited.Inherit));
                Write((int)(group.EnableSearching ?? KdbxInherited.Inherit));
                break;
        }
    }

    /// <summary>Writes the fields of one standard name, where empty is none, or all others.</summary>
    private void WriteFields(KdbxEntry entry, string? name)
    {
        KdbxField[] fields = name is null
            ?
            [
                .. entry
                    .FieldList.Where(field => !StandardFields.Contains(field.Key))
                    .OrderBy(field => field.Key, StringComparer.Ordinal),
            ]
            : [.. entry.FieldList.Where(field => field.Key == name && field.Value?.Length > 0)];
        Write(fields.Length);
        foreach (var field in fields)
        {
            if (name is null)
            {
                Write(field.Key);
            }
            Write(field.Value);
        }
    }

    private void WriteIcon(int? icon, Guid? custom)
    {
        var id = custom is { } known && !DeadIcons.Contains(known) ? known : Guid.Empty;
        Span<byte> bytes = stackalloc byte[16];
        id.TryWriteBytes(bytes);
        Write(bytes);
        Write(id == Guid.Empty ? icon ?? 0 : 0);
    }

    /// <summary>Clients write the digits in small or in capital letters.</summary>
    private void WriteColor(string? color) => Write(color?.ToUpperInvariant());

    private void WriteTags(string? tags)
    {
        string[] each =
        [
            .. (tags ?? "")
                .Split(
                    [';', ','],
                    StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries
                )
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];
        Write(each.Length);
        foreach (var tag in each)
        {
            Write(tag);
        }
    }

    /// <summary>A time that is switched off has no meaning.</summary>
    private void WriteExpiry(KdbxTimes? times) =>
        Write(times?.Expires == true ? MergeTime.Seconds(times.Expiry)?.Ticks ?? 1 : 0);

    /// <summary>Tells the parts of an entry apart, so that an unknown element counts with its place.</summary>
    internal static long Kind(KdbxNode node) =>
        node switch
        {
            KdbxEntry => 0,
            KdbxTimes => 1,
            KdbxField => 2,
            KdbxAttachment => 3,
            KdbxAutoType => 4,
            KdbxAutoTypeWindow => 5,
            KdbxCustomData => 6,
            _ => 7,
        };

    internal void WriteUnknown(KdbxNode node)
    {
        Write(node.UnknownElements.Count);
        foreach (var element in node.UnknownElements)
        {
            Write(element);
        }
    }

    /// <summary>As deep as the reader allows.</summary>
    internal void Write(UnknownElement element)
    {
        Write(element.Name);
        Write(element.Attributes.Count);
        foreach (var attribute in element.Attributes)
        {
            Write(attribute.Name);
            Write(attribute.Value);
        }
        Write(element.Content.Count);
        foreach (var part in element.Content)
        {
            Write(part.Text);
            Write(part.Element is null ? 0 : 1);
            if (part.Element is not null)
            {
                Write(part.Element);
            }
        }
    }

    internal void Write(SecretValue? value)
    {
        Write(value?.Length ?? 0);
        value?.Read(_write);
    }

    /// <summary>A missing text counts as an empty one.</summary>
    internal void Write(string? text)
    {
        var bytes = MemoryMarshal.AsBytes(text.AsSpan());
        Write(bytes.Length);
        Write(bytes);
    }

    internal void Write(long number)
    {
        Span<byte> bytes = stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, number);
        Write(bytes);
    }

    private void Write(ReadOnlySpan<byte> bytes)
    {
        while (bytes.Length > 0)
        {
            if (_held == PartBytes)
            {
                Flush();
            }
            var count = Math.Min(bytes.Length, PartBytes - _held);
            bytes[..count].CopyTo(_part.Span[_held..]);
            _held += count;
            bytes = bytes[count..];
        }
    }

    private void Flush()
    {
        _cancel.ThrowIfCancellationRequested();
        _hash.AppendData(_part.Span[.._held]);
        _held = 0;
    }
}

/// <summary>The fields every entry has. A client writes them empty, or leaves an empty one out.</summary>
internal static class StandardFields
{
    private static readonly HashSet<string?> _names =
    [
        "Title",
        "UserName",
        "Password",
        "URL",
        "Notes",
    ];

    internal static bool Contains(string? name) => _names.Contains(name);
}
