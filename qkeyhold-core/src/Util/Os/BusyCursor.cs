namespace QKeyhold.Core.Util.Os;

/// <summary>The cursor that shows while the user waits for a background task.</summary>
public enum BusyCursor
{
    /// <summary>An arrow with a progress sign: the window stays usable.</summary>
    ArrowWithProgress,

    /// <summary>The system's wait cursor.</summary>
    Wait,
}
