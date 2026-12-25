namespace QKeyhold.Tool;

/// <summary>A failure whose message is a fixed text, so it can be shown.</summary>
/// <param name="message">The text, without a path or a value.</param>
internal sealed class ToolException(string message) : IOException(message);
