namespace QKeyhold.Core.Storage;

/// <summary>Carries the result of a save that ends early.</summary>
internal sealed class SaveException(SaveResult result) : Exception
{
    internal SaveException(SaveError error)
        : this(new SaveResult.Failed(error)) { }

    internal SaveResult Result { get; } = result;
}
