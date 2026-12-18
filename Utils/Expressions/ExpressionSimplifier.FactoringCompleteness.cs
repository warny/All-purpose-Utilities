namespace Utils.Mathematics.Expressions;

/// <summary>
/// The switches of mission M2 — FACTORING-COMPLETENESS (<c>docs/expressions/SimplifierFlatten.md</c> §43): the common factors of the
/// coefficient of a binary factoring (H), the greatest common divisor of the numeric coefficients (D), the multiplicities of atomic bases
/// (B) and the recognition of dispersed composite factors (E). Each switch restores the engine of <c>master</c> <c>f3ec4f73</c> for its
/// part, for the audits and the tests only; none is an option of the engine.
/// </summary>
public partial class ExpressionSimplifier
{
    /// <summary>Backing field of <see cref="CoefficientCommonFactorsDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_coefficientCommonFactorsDisabled;

    /// <summary>Backing field of <see cref="CoefficientGcdDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_coefficientGcdDisabled;

    /// <summary>Backing field of <see cref="AtomicBaseMultiplicityDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_atomicBaseMultiplicityDisabled;

    /// <summary>Backing field of <see cref="CompositeGroupRecognitionDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_compositeGroupRecognitionDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the coefficient of a binary factoring keeps the historical canonicalization of K (H off:
    /// <c>(2 + 2 * (y * (x1 + x2))) + 2 * y</c> needs two calls again). Audits and tests only; <see langword="false"/> by default.
    /// </summary>
    internal static bool CoefficientCommonFactorsDisabled
    {
        get => t_coefficientCommonFactorsDisabled;
        set => t_coefficientCommonFactorsDisabled = value;
    }

    /// <summary>
    /// Gets or sets, for this thread, whether the global factoring factors only coefficients of equal magnitudes (D off:
    /// <c>6*a*x + 9*a*y + b</c> gives <c>b + a*(6*x + 9*y)</c> again instead of <c>b + 3*(a*(2*x + 3*y))</c>). Audits and tests only;
    /// <see langword="false"/> by default.
    /// </summary>
    internal static bool CoefficientGcdDisabled
    {
        get => t_coefficientGcdDisabled;
        set => t_coefficientGcdDisabled = value;
    }

    /// <summary>
    /// Gets or sets, for this thread, whether only parameters are bases with a multiplicity in the global factoring (B off:
    /// <c>Sin(x) ** 2 + Sin(x)</c> stays). Audits and tests only; <see langword="false"/> by default.
    /// </summary>
    internal static bool AtomicBaseMultiplicityDisabled
    {
        get => t_atomicBaseMultiplicityDisabled;
        set => t_atomicBaseMultiplicityDisabled = value;
    }

    /// <summary>
    /// Gets or sets, for this thread, whether the global factoring ignores the terms of a sum factor dispersed in the chain (E off:
    /// <c>(x + y) * a - (x + y)</c> stays). Audits and tests only; <see langword="false"/> by default.
    /// </summary>
    internal static bool CompositeGroupRecognitionDisabled
    {
        get => t_compositeGroupRecognitionDisabled;
        set => t_compositeGroupRecognitionDisabled = value;
    }

    /// <summary>
    /// Gets or sets, for this thread, every switch of mission M2 at once: <see langword="true"/> gives the engine of <c>master</c>
    /// <c>f3ec4f73</c>. Reads <see langword="true"/> only when every switch is set.
    /// </summary>
    internal static bool FactoringCompletenessDisabled
    {
        get => t_coefficientCommonFactorsDisabled && t_coefficientGcdDisabled && t_atomicBaseMultiplicityDisabled && t_compositeGroupRecognitionDisabled;
        set
        {
            t_coefficientCommonFactorsDisabled = value;
            t_coefficientGcdDisabled = value;
            t_atomicBaseMultiplicityDisabled = value;
            t_compositeGroupRecognitionDisabled = value;
        }
    }
}
