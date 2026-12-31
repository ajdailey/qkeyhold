using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Xml;

/// <summary>The child elements of an element. After <see cref="Next"/> the caller reads the child.</summary>
/// <param name="cursor">The document.</param>
/// <param name="node">Receives what has no place in the model.</param>
/// <param name="depth">The depth of the parent; -1 when it is empty.</param>
internal sealed class XmlChildren(XmlCursor cursor, KdbxNode node, int depth)
{
    private int _index = -1;

    /// <summary>The name of the child.</summary>
    internal string Name => cursor.Name;

    /// <summary>Moves to the next child, or behind the parent when there is none.</summary>
    internal bool Next()
    {
        _index++;
        return depth >= 0 && cursor.MoveToChild(depth);
    }

    /// <summary>Reads a value; one that breaks its form is kept as unknown.</summary>
    /// <param name="parse">Returns null for a text in another form.</param>
    /// <param name="canBeEmpty">Whether clients write the element without a text when there is no value.</param>
    internal T? Value<T>(Func<string, T?> parse, bool canBeEmpty = false)
        where T : struct
    {
        var name = Name;
        var text = cursor.ReadForm();
        var value = parse(text);
        if (value is null && !(canBeEmpty && text.Length == 0))
        {
            node.AddUnknown(cursor.Keep(_index, name, text));
        }
        return value;
    }

    /// <summary>Reads a free text.</summary>
    internal string Text() => cursor.ReadString();

    /// <summary>
    /// Keeps the child, which has no place in the model. One the format knows is a reason not to save, also
    /// in a namespace: the model could not keep that, and other programs read the element as the known one.
    /// </summary>
    internal void Unknown()
    {
        if (ElementNames.Has(cursor.LocalName))
        {
            cursor.Note(ReadOnlyReason.UnknownContent);
        }
        node.AddUnknown(cursor.ReadUnknown(_index));
    }
}
