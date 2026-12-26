namespace QKeyhold.Crypto.Tests;

/// <summary>Every form of the code. .NET computes a vector the processor lacks in parts.</summary>
internal static class Forms
{
    internal static VectorForm[] All { get; } =
    [VectorForm.Plain, VectorForm.Vector128, VectorForm.Vector256];

    /// <summary>Their names, for a test method, which takes no internal type.</summary>
    internal static string[] Names { get; } = Enum.GetNames<VectorForm>();

    internal static VectorForm Of(string name) => Enum.Parse<VectorForm>(name);
}
