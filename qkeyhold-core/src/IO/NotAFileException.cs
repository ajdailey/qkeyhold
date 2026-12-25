namespace QKeyhold.Core.IO;

/// <summary>A path leads to a pipe, a socket or a device.</summary>
public sealed class NotAFileException()
    : IOException("The path leads to a pipe, a socket or a device, not a file.");
