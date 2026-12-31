namespace QKeyhold.Kdbx.Model;

/// <summary>An element of the document that can hold elements this program does not know.</summary>
public abstract class KdbxNode
{
    private List<UnknownElement>? _unknown;

    /// <summary>
    /// The elements without a place in the model: unknown ones, a second one of a kind that belongs
    /// there once, and known ones with an unreadable value.
    /// </summary>
    public IReadOnlyList<UnknownElement> UnknownElements => _unknown ?? [];

    internal void AddUnknown(UnknownElement element) => (_unknown ??= []).Add(element);

    /// <summary>
    /// Takes over the unknown elements of another node. Both share the list, which nothing changes once
    /// the file is read.
    /// </summary>
    internal void ShareUnknown(KdbxNode from) => _unknown = from._unknown;

    /// <summary>Puts a list of its own in place of the unknown elements.</summary>
    internal void SetUnknown(List<UnknownElement>? elements) => _unknown = elements;
}

/// <summary>A list in the document, which can hold unknown elements too.</summary>
/// <typeparam name="T">The kind of its items.</typeparam>
public sealed class KdbxList<T> : KdbxNode
{
    /// <summary>The items in the order of the file.</summary>
    public IReadOnlyList<T> Items => ItemList;

    internal List<T> ItemList { get; } = [];
}

/// <summary>An element kept as it was in the file.</summary>
/// <param name="Index">Its place among all child elements of its parent, from 0.</param>
/// <param name="Name">The name with its prefix.</param>
/// <param name="Attributes">The attributes in the order of the file.</param>
/// <param name="Content">Texts and elements in the order of the file.</param>
public sealed record UnknownElement(
    int Index,
    string Name,
    IReadOnlyList<AttributeText> Attributes,
    IReadOnlyList<UnknownContent> Content
);

/// <summary>An attribute of an <see cref="UnknownElement"/>.</summary>
/// <param name="Name">The name with its prefix.</param>
/// <param name="Value">The value.</param>
public sealed record AttributeText(string Name, string Value)
{
    /// <summary>Never the value.</summary>
    public override string ToString() => "(attribute)";
}

/// <summary>A part of an <see cref="UnknownElement"/>: a text or an element.</summary>
/// <param name="Text">
/// The text, or null. It is protected when the element was encrypted with the key stream.
/// </param>
/// <param name="Element">The element, or null.</param>
public sealed record UnknownContent(SecretValue? Text, UnknownElement? Element);
