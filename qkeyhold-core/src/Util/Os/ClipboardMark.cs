namespace QKeyhold.Core.Util.Os;

/// <summary>A format on the clipboard that says something about the text beside it.</summary>
/// <param name="Format">The name the system knows it by.</param>
/// <param name="Content">What the format holds.</param>
public sealed record ClipboardMark(string Format, ReadOnlyMemory<byte> Content);
