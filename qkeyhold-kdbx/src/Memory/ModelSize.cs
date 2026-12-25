using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Memory;

/// <summary>
/// The bytes the parts of a model take in a 64-bit process, not less than they really do: the object,
/// the lists it always has with their first array, and its place in the list of its parent.
/// <c>RetainedMemoryTests</c> compares them with what the runtime allocates.
/// </summary>
internal static class ModelSize
{
    /// <summary>A <see cref="SecretValue"/> without its bytes.</summary>
    internal const int Value = 64;

    /// <summary>The place of an attachment's content in the dictionary.</summary>
    internal const int AttachmentPlace = 64;

    /// <summary>
    /// The place of a text in the name table of the parser, which keeps it until the document ends.
    /// </summary>
    internal const int NamePlace = 64;

    /// <summary>An unknown element without its name, its attributes and its parts.</summary>
    internal const int Unknown = 320;

    /// <summary>A text or an element in an unknown element.</summary>
    internal const int UnknownPart = 64;

    /// <summary>An attribute without its name and its value.</summary>
    internal const int Attribute = 64;

    /// <summary>A string.</summary>
    internal static long Of(string text) => text.Length == 0 ? 0 : 32 + (2L * text.Length);

    /// <summary>
    /// The name of an unknown element or attribute. The parser keeps the local part, the prefix and
    /// both together as texts of their own.
    /// </summary>
    internal static long OfName(string name)
    {
        var size = NamePlace + Of(name);
        // The local part and the prefix have the characters of the whole without the colon.
        return name.Contains(':', StringComparison.Ordinal)
            ? size + (2 * NamePlace) + 64 + (2L * name.Length)
            : size;
    }

    /// <summary>An attribute with its name and its value.</summary>
    internal static long OfAttribute(string name, string value) =>
        Attribute
        + OfName(name)
        + Of(value)
        // The parser keeps the address of a namespace like a name.
        + (
            name == "xmlns" || name.StartsWith("xmlns:", StringComparison.Ordinal)
                ? NamePlace + Of(value)
                : 0
        );

    /// <summary>A node without its texts, its values and its unknown elements.</summary>
    internal static long Of(KdbxNode node) =>
        node switch
        {
            KdbxEntry => 368,
            KdbxGroup => 400,
            KdbxTimes => 144,
            KdbxField or KdbxAutoTypeWindow => 64,
            KdbxAttachment or KdbxCustomData or KdbxDeletedObject => 80,
            KdbxIcon => 96,
            KdbxAutoType => 160,
            _ => 512,
        };
}
