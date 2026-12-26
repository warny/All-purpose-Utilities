namespace Utils.Parser.Runtime;

/// <summary>
/// Defines normalized observation status values exposed by the runtime observation contract.
/// </summary>
public enum ParserRuntimeObservationStatus
{
    /// <summary>The observed work is still in progress.</summary>
    Active,
    /// <summary>The observed work completed successfully.</summary>
    Completed,
    /// <summary>The observed work failed to match.</summary>
    Failed,
    /// <summary>The observed work was discarded before completion.</summary>
    Pruned,
    /// <summary>The status of the observed work is not known.</summary>
    Unknown
}
