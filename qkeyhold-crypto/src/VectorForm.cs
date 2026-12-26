using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace QKeyhold.Crypto;

/// <summary>How the code computes. Every form gives the same result on every processor.</summary>
internal enum VectorForm
{
    /// <summary>One number at a time.</summary>
    Plain,

    /// <summary>Vectors of 128 bits.</summary>
    Vector128,

    /// <summary>Vectors of 256 bits.</summary>
    Vector256,
}

/// <summary>Chooses the form.</summary>
internal static class VectorForms
{
    /// <summary>The fastest form of this processor.</summary>
    internal static VectorForm Best =>
        Avx2.IsSupported ? VectorForm.Vector256
        : Vector128.IsHardwareAccelerated ? VectorForm.Vector128
        : VectorForm.Plain;
}
