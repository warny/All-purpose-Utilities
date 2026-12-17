namespace Utils.Mathematics.Expressions;

/// <summary>
/// The switches of mission M1 — CONVERGENCE (<c>docs/expressions/SimplifierFlatten.md</c> §42): the finishing of a unit divisor left by
/// a division rule (R2), the merge of identical reciprocal terms (R3) and the composite terms of a factored coefficient (R1, KM). Each
/// switch restores the engine of <c>master</c> <c>9c24820f</c> for its part, for the audits and the tests only.
/// </summary>
public partial class ExpressionSimplifier
{
    /// <summary>Backing field of <see cref="UnitDivisorFinishingDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_unitDivisorFinishingDisabled;

    /// <summary>Backing field of <see cref="ReciprocalMergeDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_reciprocalMergeDisabled;

    /// <summary>Backing field of <see cref="CompositeCoefficientTermsDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_compositeCoefficientTermsDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether a division rule whose operands are not finished keeps a divisor equal to <c>1</c> (R2 off:
    /// <c>(1 / 0) / (-1 / x)</c> gives <c>-((Infinity * x) / 1)</c> again). Audits and tests only; <see langword="false"/> by default.
    /// </summary>
    internal static bool UnitDivisorFinishingDisabled
    {
        get => t_unitDivisorFinishingDisabled;
        set => t_unitDivisorFinishingDisabled = value;
    }

    /// <summary>
    /// Gets or sets, for this thread, whether a reciprocal term <c>1 / d</c> is an opaque term of the additive canonicalization (R3 off:
    /// <c>x ** -1 + x ** -1</c> gives <c>(1 / x) + (1 / x)</c> again). Audits and tests only; <see langword="false"/> by default.
    /// </summary>
    internal static bool ReciprocalMergeDisabled
    {
        get => t_reciprocalMergeDisabled;
        set => t_reciprocalMergeDisabled = value;
    }

    /// <summary>
    /// Gets or sets, for this thread, whether the K finishing of a factored coefficient refuses its small composite terms (KM off:
    /// <c>2 * sin(x) + 2 * (1 + sin(x))</c> needs two calls again). Audits and tests only; <see langword="false"/> by default.
    /// </summary>
    internal static bool CompositeCoefficientTermsDisabled
    {
        get => t_compositeCoefficientTermsDisabled;
        set => t_compositeCoefficientTermsDisabled = value;
    }

    /// <summary>
    /// Gets or sets, for this thread, every switch of mission M1 at once: <see langword="true"/> gives the engine of <c>master</c>
    /// <c>9c24820f</c> for the three causes (the single walk of the coefficient admission, L-19, is not switched: it takes the same
    /// decisions). Reads <see langword="true"/> only when the three switches are set.
    /// </summary>
    internal static bool ConvergenceDisabled
    {
        get => t_unitDivisorFinishingDisabled && t_reciprocalMergeDisabled && t_compositeCoefficientTermsDisabled;
        set
        {
            t_unitDivisorFinishingDisabled = value;
            t_reciprocalMergeDisabled = value;
            t_compositeCoefficientTermsDisabled = value;
        }
    }
}
