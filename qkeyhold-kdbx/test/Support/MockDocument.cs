using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>Opens a <see cref="MockFile"/>.</summary>
internal static class MockDocument
{
    /// <summary>Opens a file that must open.</summary>
    internal static KdbxDatabase Open(MockFile file)
    {
        using var credentials = Fixture.Credentials(Fixture.Password);
        return Assert.IsType<KdbxDatabase>(
            Assert.IsType<OpenResult.Opened>(Fixture.Open(file.Build(), credentials)).Database
        );
    }

    /// <summary>Opens a file and returns why it is for reading only.</summary>
    internal static IReadOnlyList<ReadOnlyReason> Reasons(MockFile file)
    {
        using var database = Open(file);
        return database.ReadOnlyReasons;
    }
}
