using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>Opens a <see cref="MockFile"/>.</summary>
internal static class MockDocument
{
    /// <summary>Opens a file that must open.</summary>
    internal static KdbxDatabase Open(MockFile file) => Open(file.Build());

    /// <summary>Opens a file that must open.</summary>
    internal static KdbxDatabase Open(byte[] file) => Open(file, new KdbxLimits());

    /// <summary>Opens a file that must open under limits.</summary>
    internal static KdbxDatabase Open(byte[] file, KdbxLimits limits)
    {
        using var credentials = Fixture.Credentials(Fixture.Password);
        return Fixture.Opened(Fixture.Open(file, credentials, new KdbxReader(limits)));
    }

    /// <summary>Opens a file and returns why it is for reading only.</summary>
    internal static IReadOnlyList<ReadOnlyReason> Reasons(MockFile file)
    {
        using var database = Open(file);
        return database.ReadOnlyReasons;
    }
}
