namespace QKeyhold.Testing;

/// <summary>The system in two days, when what killed runs left is old enough to go.</summary>
internal sealed class LaterClock : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow.AddDays(2);
}
