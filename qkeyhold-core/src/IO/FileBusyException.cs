namespace QKeyhold.Core.IO;

/// <summary>Another program changed a file at each try to read it.</summary>
public sealed class FileBusyException() : IOException("Another program keeps changing the file.");
