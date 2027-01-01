namespace QKeyhold.App.View;

/// <summary>A kind of field of an entry.</summary>
public enum FieldKind
{
    /// <summary>The password.</summary>
    Password,

    /// <summary>The user name.</summary>
    UserName,

    /// <summary>The address.</summary>
    Address,

    /// <summary>The notes.</summary>
    Notes,

    /// <summary>One of <see cref="DetailsForm.Fields"/>.</summary>
    Other,
}

/// <summary>Names a field of the selected entry.</summary>
/// <param name="Kind">The kind.</param>
/// <param name="Index">For <see cref="FieldKind.Other"/> its place in <see cref="DetailsForm.Fields"/>.</param>
public readonly record struct FieldPlace(FieldKind Kind, int Index = 0);
