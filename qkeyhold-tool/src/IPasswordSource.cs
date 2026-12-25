using QKeyhold.Core.Security;

namespace QKeyhold.Tool;

/// <summary>Where a password comes from. The caller disposes what it gets.</summary>
internal interface IPasswordSource
{
    /// <summary>Asks at the terminal and shows nothing of the answer.</summary>
    /// <exception cref="IOException">There is no terminal, or the answer is too long.</exception>
    SecretText Ask();

    /// <summary>Reads the first line of a file descriptor, UTF-8.</summary>
    /// <exception cref="IOException">It cannot be read, is no UTF-8 or is too long.</exception>
    SecretText Read(int descriptor);
}
