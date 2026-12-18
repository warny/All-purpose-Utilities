using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Utils.Expressions;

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

    /// <summary>
    /// Whether a factor of a monomial is a multiplicity of a base for the global factoring: a parameter or an integer power of one
    /// (<see cref="IsMultiplicityBase"/>, missions FLATTEN-MULT-GLOBAL I3 and #740 R5), or, since mission M2 (phase B), an atomic factor
    /// or an integer power of one (<see cref="IsAtomicBase"/>): <c>Sin(x) ** 2</c> is the multiplicity 2 of the base <c>Sin(x)</c>, so
    /// <c>Sin(x) ** 2 + Sin(x)</c> shares the candidate <c>Sin(x)</c> of the smallest multiplicity.
    /// </summary>
    /// <param name="factor">A factor of a monomial.</param>
    /// <param name="base">Receives its base: <paramref name="factor"/> itself for a multiplicity of <c>1</c>.</param>
    /// <param name="exponent">Receives its multiplicity, in <c>[1, 2^53]</c>.</param>
    /// <returns><see langword="true"/> for such a factor.</returns>
    /// <remarks>
    /// <para>
    /// <b>Exactness and the contract.</b> The multiplicities are exact integers, removed and rebuilt by <see cref="PowerOfBase"/> as for a
    /// parameter (R13): <c>B ** m * B ** (k - m)</c> stands for <c>B ** k</c> within the reassociation latitude of the symbolic contract
    /// (S3), exactly as <c>x ** m * x ** (k - m)</c> does. An atomic base is inert, so evaluating it once per factor instead of once per
    /// power moves no observable effect.
    /// </para>
    /// <para>
    /// <b>Gates.</b> The historical gates of the parameter powers apply (<see cref="PowerFactoringDisabled"/>, an operation that may run
    /// user code keeps atomic factors); <see cref="AtomicBaseMultiplicityDisabled"/> restores the parameters alone.
    /// </para>
    /// </remarks>
    private static bool IsFactoringBase(Expression factor, [NotNullWhen(true)] out Expression? @base, out long exponent)
    {
        if (IsMultiplicityBase(factor, out ParameterExpression? parameter, out exponent))
        {
            @base = parameter;
            return true;
        }

        @base = null;
        exponent = 0;
        if (t_atomicBaseMultiplicityDisabled || t_powerFactoringDisabled || !ReferenceEquals(factor.Type, typeof(double)) || ExpressionResourceBudget.UserCodeReachable) return false;
        if (factor is BinaryExpression { NodeType: ExpressionType.Power, Left: var powered, Right: ConstantExpression constant } power
            && IsOrdinaryBinaryArithmetic(power)
            && TryGetIntegerExponent(constant, out long value)
            && value >= 2
            && IsAtomicBase(powered))
        {
            @base = powered;
            exponent = value;
            return true;
        }

        if (!IsAtomicBase(factor)) return false;
        @base = factor;
        exponent = 1;
        return true;
    }

    /// <summary>
    /// Whether <paramref name="expression"/> is an atomic base of mission M2 (phase B): an inert <see cref="double"/> call of a runtime method
    /// (<c>Sin(x)</c>) or an inert factor sum (<c>x + y</c>), the factors a canonical product keeps whole. A parameter is the historical base
    /// (<see cref="IsMultiplicityBase"/>); a product, a quotient, a power or a negation is decomposed by the analysis, never a base.
    /// </summary>
    /// <param name="expression">A factor, or the base of a power factor.</param>
    /// <returns><see langword="true"/> for an atomic base.</returns>
    /// <remarks>Type tests first, the provenance of a method before anything reads it (S5 A-10), then one effect analysis of the base.</remarks>
    private static bool IsAtomicBase(Expression expression)
    {
        if (!ReferenceEquals(expression.Type, typeof(double))) return false;
        bool shape = expression switch
        {
            MethodCallExpression call => ExpressionReflectionProvenance.IsRuntime(call.Method),
            BinaryExpression { NodeType: ExpressionType.Add or ExpressionType.Subtract } sum => IsOrdinaryBinaryArithmetic(sum),
            _ => false,
        };

        return shape && ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(expression));
    }

    /// <summary>
    /// Whether <paramref name="term"/> is a numeric constant times an ordinary sum, in either order (<c>2 * (x1 + x2)</c>): the term the
    /// analysis of the global factoring keeps opaque (<see cref="AdditiveTermAnalysis.Decompose"/>: its factor part is a lone sum), whose
    /// coefficient only the binary factoring rules compare with another term's. By type tests only.
    /// </summary>
    /// <param name="term">A collected term of a coefficient.</param>
    /// <returns><see langword="true"/> for such a product.</returns>
    private static bool IsCoefficientTimesSum(Expression term)
        => term is BinaryExpression { NodeType: ExpressionType.Multiply } product
            && ((product.Left is ConstantExpression && IsOrdinaryAdditiveNode(product.Right)) || (product.Right is ConstantExpression && IsOrdinaryAdditiveNode(product.Left)))
            && IsOrdinaryBinaryArithmetic(product);

    /// <summary>
    /// Whether an integer power of a call is a factorable factor (mission M2, phase B, <see cref="IsFactorableFactor"/>): an ordinary
    /// <see cref="double"/> power, by an integer constant of at least <c>2</c> and at most 2^53, of a factorable call
    /// (<see cref="IsFactorableCall"/>), which counts as the one call a factorable term may hold. The admission is widened by that shape
    /// only, the multiplicity the global factoring reads (<see cref="IsFactoringBase"/>): <c>Sin(x) ** 2 + Sin(x)</c> is factorable,
    /// <c>Sin(x) * Sin(y) + Sin(x)</c> (two calls in a term) stays refused.
    /// </summary>
    /// <param name="power">The power node.</param>
    /// <param name="powered">Its base, a call.</param>
    /// <param name="exponent">Its exponent.</param>
    /// <param name="type">The type of the chain.</param>
    /// <param name="calls">The number of calls met in the term so far; incremented for this one.</param>
    /// <returns><see langword="true"/> for such a power, while <see cref="AtomicBaseMultiplicityDisabled"/> and <see cref="PowerFactoringDisabled"/> are off.</returns>
    /// <remarks>Type tests first, then the exponent's value, the operator and the call (whose provenance it checks before reading its method).</remarks>
    private static bool IsFactorableCallPower(BinaryExpression power, MethodCallExpression powered, ConstantExpression exponent, Type type, ref int calls)
    {
        if (t_atomicBaseMultiplicityDisabled
            || t_powerFactoringDisabled
            || !ReferenceEquals(power.Type, type)
            || !ReferenceEquals(type, typeof(double))
            || !TryGetIntegerExponent(exponent, out long value)
            || value < 2
            || !IsOrdinaryBinaryArithmetic(power)
            || ++calls > 1
            || !IsFactorableCall(powered, type))
        {
            return false;
        }

        // The squares of the identity sin² + cos² = 1 (AdditionOfCos2andSin2Number), recorded for IsFactorableChain; the name is read only
        // once IsFactorableCall checked the provenance and the declaring type (Math or double).
        if (value == 2)
        {
            t_trigonometricSquares |= powered.Method.Name switch
            {
                nameof(Math.Sin) => SineSquare,
                nameof(Math.Cos) => CosineSquare,
                _ => 0,
            };
        }

        return true;
    }

    /// <summary>The bit of <see cref="t_trigonometricSquares"/> for a square of a sine.</summary>
    private const int SineSquare = 1;

    /// <summary>The bit of <see cref="t_trigonometricSquares"/> for a square of a cosine.</summary>
    private const int CosineSquare = 2;

    /// <summary>Both bits of <see cref="t_trigonometricSquares"/>: a chain where the identity <c>sin² + cos² = 1</c> may apply.</summary>
    private const int BothTrigonometricSquares = SineSquare | CosineSquare;

    /// <summary>
    /// The squares of a sine and of a cosine met by the walk of <see cref="IsFactorableChain"/> running on this thread (mission M2, phase B):
    /// a chain holding both is refused, as before the call powers were admitted, so that the identity <c>sin² + cos² = 1</c> keeps applying
    /// level by level, whatever their arguments. Saved, cleared and restored by <see cref="IsFactorableChain"/>.
    /// </summary>
    [ThreadStatic]
    private static int t_trigonometricSquares;

    /// <summary>
    /// The factor <c>base ** exponent</c> of the global factoring: the base itself for <c>1</c> (<see cref="PowerOfParameter"/> for a
    /// parameter, an ordinary <see cref="double"/> power of an atomic base otherwise, mission M2 phase B).
    /// </summary>
    /// <param name="base">A base of <see cref="IsFactoringBase"/>.</param>
    /// <param name="exponent">A positive exponent.</param>
    /// <returns>The factor.</returns>
    /// <exception cref="InvalidOperationException">The exponent is not in <c>[1, 2^53]</c> (R13, never reached by the callers).</exception>
    private static Expression PowerOfBase(Expression @base, long exponent)
    {
        if (@base is ParameterExpression parameter) return PowerOfParameter(parameter, exponent);
        if (exponent < 1 || exponent > MultiplicativeMaxExponent) throw new InvalidOperationException($"The exponent {exponent} of a rebuilt power is outside [1, 2^53].");
        return exponent == 1 ? @base : Expression.Power(@base, Expression.Constant((double)exponent));
    }
}
