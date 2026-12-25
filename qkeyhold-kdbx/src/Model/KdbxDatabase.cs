using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Memory;

namespace QKeyhold.Kdbx.Model;

/// <summary>An open KDBX database, with everything its file held.</summary>
public sealed class KdbxDatabase : KdbxNode, IOpenDatabase
{
    private readonly SecretPool _pool;

    internal KdbxDatabase(SecretPool pool) => _pool = pool;

    /// <summary>The settings of the header.</summary>
    public required KdbxHeader FileHeader { get; init; }

    /// <summary>The cipher of the protected values.</summary>
    public required InnerCipherKind InnerCipher { get; init; }

    /// <summary>Fields of the inner header this program does not know.</summary>
    public IReadOnlyList<UnknownInnerField> UnknownInnerFields { get; init; } = [];

    /// <summary>
    /// The contents of the attachments, by the number <see cref="KdbxAttachment.Reference"/> names,
    /// unused ones included.
    /// </summary>
    public required IReadOnlyDictionary<int, SecretValue> Attachments { get; init; }

    /// <summary>The settings and shared data.</summary>
    public required KdbxMeta Meta { get; init; }

    /// <summary>The element that holds the root group and the deleted objects.</summary>
    public required KdbxRoot Root { get; init; }

    /// <inheritdoc/>
    public DatabaseHeader Header => FileHeader.Summary;

    /// <inheritdoc/>
    public required IReadOnlyList<ReadOnlyReason> ReadOnlyReasons { get; init; }

    /// <inheritdoc/>
    public required DatabaseContents Contents { get; init; }

    /// <summary>
    /// Clears every <see cref="SecretValue"/> of the database, on any thread and without waiting. A
    /// <see cref="SecretValue.Read"/> that is running sees its whole value; the clearing follows it.
    /// </summary>
    public void Dispose() => _pool.Dispose();
}

/// <summary>The groups and the deleted objects.</summary>
public sealed class KdbxRoot : KdbxNode
{
    /// <summary>The root group.</summary>
    public required KdbxGroup Group { get; init; }

    /// <summary>What was deleted, or null when the file has no list.</summary>
    public KdbxList<KdbxDeletedObject>? DeletedObjects { get; set; }
}
