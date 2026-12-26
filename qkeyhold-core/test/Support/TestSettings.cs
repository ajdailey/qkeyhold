using System.Globalization;

namespace QKeyhold.Testing;

/// <summary>Shared test settings.</summary>
internal static class TestSettings
{
    /// <summary>
    /// The longest wait for an event, which costs nothing when the test passes. The variable
    /// <c>QKEYHOLD_TEST_WAIT_SECONDS</c> raises it on a slow computer.
    /// </summary>
    internal static readonly TimeSpan Bound = TimeSpan.FromSeconds(
        Number("QKEYHOLD_TEST_WAIT_SECONDS", 30, 1, 3600)
    );

    /// <summary>
    /// The longest wait for all that a process of its own does: its start, the work and a search of its
    /// memory. On a busy computer that takes longer than one event. It is below <see cref="HangLimit"/>.
    /// </summary>
    internal static readonly TimeSpan ProcessBound = 3 * Bound;

    /// <summary>
    /// The time after which <see cref="HangWatchdog"/> ends the process: 120 s unless
    /// <see cref="Bound"/> is raised. A test that fails in a wait ends after one bound or two, so a
    /// test past four waits for something without one.
    /// </summary>
    internal static readonly TimeSpan HangLimit = 4 * Bound;

    /// <summary>The seed of the tests with random output; <c>QKEYHOLD_FUZZ_SEED</c> changes it.</summary>
    internal static readonly int FuzzSeed = Number(
        "QKEYHOLD_FUZZ_SEED",
        1,
        int.MinValue,
        int.MaxValue
    );

    /// <summary>The bytes such a test sends; <c>QKEYHOLD_FUZZ_BYTES</c> changes it.</summary>
    internal static readonly int FuzzBytes = Number(
        "QKEYHOLD_FUZZ_BYTES",
        4_000_000,
        1,
        int.MaxValue
    );

    /// <summary>
    /// Reads a variable. A value out of range fails the run: with the default in its place, a
    /// result would not mean what the caller thinks.
    /// </summary>
    internal static int Number(string name, int otherwise, int least, int most) =>
        Environment.GetEnvironmentVariable(name) is not { Length: > 0 } text ? otherwise
        : int.TryParse(
            text,
            NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture,
            out var value
        )
        && value >= least
        && value <= most
            ? value
        : throw new InvalidOperationException($"{name} is not a number from {least} to {most}.");
}
