using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// Mission M3 — canonical forms (<c>docs/expressions/SimplifierFlatten.md</c> §45): one sign convention for the lone products and
/// quotients (L-11, P2). The sign is analytical while a chain is normalized (<see cref="MultiplicativeNormalForm.Negated"/>, the sign of
/// the coefficients, the magnitude index of the additive analysis); at the reconstruction two signs cancel, and a lone sign keeps the
/// place it has on <c>master</c>: the convention removes signs, it never adds a node to move one.
/// </summary>
/// <remarks>
/// <para>
/// <b>The convention.</b> <c>(-2) * (-x)</c> and <c>-(-2 * x)</c> give <c>2 * x</c> (was <c>-(-2 * x)</c>); <c>(-x) / -2</c> and
/// <c>-(x / -2)</c> give <c>x / 2</c>; <c>(-3 * x) / -2</c> gives <c>(3 * x) / 2</c> and <c>-3 / (-2 * x)</c> gives <c>3 / (2 * x)</c>.
/// Unchanged: <c>-(4 * x)</c>, <c>-4 * x</c>, <c>x / -2</c>, <c>(-x) / y</c> and <c>x / (-y)</c> (<c>-(x / y)</c>), and <c>-(-3 / x)</c>,
/// the negation of a quotient of constant dividend (§45).
/// </para>
/// <para>
/// <b>Exactness.</b> The negation is exact and the IEEE-754 multiplication and division are symmetric in the sign of each operand, so
/// <c>-(c * t)</c>, <c>(-c) * t</c>, <c>-(t / c)</c> and <c>t / (-c)</c> are bit for bit the same value for every <c>t</c> (signed zeros
/// and infinities included; only the sign bit of a <c>NaN</c> may differ, which no comparison observes); in the wrapping integral
/// arithmetic the same identities hold modulo 2^n. Nothing is evaluated, moved or merged: the reconstruction only chooses where the sign
/// is written.
/// </para>
/// <para>
/// <b>Switch.</b> <see cref="CanonicalSignConventionDisabled"/> restores the reconstruction of <c>master</c> <c>79c946b9</c>.
/// </para>
/// </remarks>
public partial class ExpressionSimplifier
{
    /// <summary>Backing field of <see cref="CanonicalSignConventionDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_canonicalSignConventionDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the reconstruction keeps the historical sign places (M3 off: <c>-(4 * x)</c>, <c>x / -2</c>
    /// and <c>-(-2 * x)</c> as on <c>master</c> <c>79c946b9</c>). Audits and tests only; <see langword="false"/> by default.
    /// </summary>
    internal static bool CanonicalSignConventionDisabled
    {
        get => t_canonicalSignConventionDisabled;
        set => t_canonicalSignConventionDisabled = value;
    }

    /// <summary>
    /// The negation of a product <c>c * t</c> of negative coefficient, or of a quotient <c>t / c</c> of negative constant divisor and plain
    /// dividend, cancelled with that sign (M3): <c>(-c) * t</c>, <c>t / (-c)</c>.
    /// </summary>
    /// <param name="operand">The operand of the negation.</param>
    /// <param name="folded">Receives the product or quotient with the positive constant, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the sign was carried by the coefficient.</returns>
    /// <remarks>
    /// Only an ordinary operator (<see cref="IsOrdinaryBinaryArithmetic(BinaryExpression)"/>: no user, lifted or checked operator) of the
    /// constant's type, a finite non-zero coefficient of a floating type or an integral one <see cref="TryNegateConstant"/> negates (a
    /// <c>NaN</c> or infinite coefficient keeps the negation, left to the policies of the special constants), and a quotient's dividend is
    /// never a constant (<c>-(3 / 4)</c> folds elsewhere). Type tests and runtime reflection objects only; a dividend is read down to four
    /// levels (<see cref="IsPlainDividend"/>).
    /// </remarks>
    private static bool TryCarrySignByCoefficient(Expression operand, [NotNullWhen(true)] out Expression? folded)
    {
        folded = null;
        if (t_canonicalSignConventionDisabled || DualSignConventionDisabled) return false;

        // P2: -(t / c) with a negative divisor is t / (-c) (-(x / -2) is x / 2).
        if (TryCancelDivisorSign(operand, out folded)) return true;

        // A quotient c / u keeps its negation: the canonical sums keep 0 - (c / u) for it, which a fold here would only reach at the
        // next call (12 cases fixed at call 2 in the stability campaign, §45).
        if (operand is not BinaryExpression { NodeType: ExpressionType.Multiply, Left: ConstantExpression coefficient } binary) return false;
        if (!IsOrdinaryBinaryArithmetic(binary) || !ReferenceEquals(binary.Type, coefficient.Type)) return false;
        // Only a negative coefficient absorbs the negation (-(-2 * x) is 2 * x): the result holds one sign fewer, never one more, so the
        // sums keep their DUAL forms (0 - (3 * z) stays, -(4 * x) stays, the decision recorded in §45 for the owner).
        bool admitted = coefficient.Value switch
        {
            double value => double.IsFinite(value) && value < 0,
            float value => float.IsFinite(value) && value < 0,
            int value => value < 0 && value != int.MinValue,
            long value => value < 0 && value != long.MinValue,
            _ => false,
        };
        if (!admitted || !TryNegateConstant(coefficient, out ConstantExpression? negated)) return false;
        folded = binary.Update(negated, binary.Conversion, binary.Right);
        return true;
    }

    /// <summary>
    /// The opposite of a quotient <c>t / c</c> of negative constant divisor and plain dividend: <c>t / (-c)</c>, one sign fewer than its negation
    /// (P2). Used for a negation and for a subtracted term of a canonical sum (<see cref="NormalizeSubtractedCoefficients"/>:
    /// <c>z - (x / -2)</c> is <c>z + (x / 2)</c>), so both write the same form at the same call.
    /// </summary>
    /// <param name="operand">The quotient.</param>
    /// <param name="folded">Receives <c>t / (-c)</c>, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> for such a quotient, while the convention is on.</returns>
    private static bool TryCancelDivisorSign(Expression operand, [NotNullWhen(true)] out Expression? folded)
    {
        folded = null;
        if (t_canonicalSignConventionDisabled || DualSignConventionDisabled) return false;
        if (operand is not BinaryExpression { NodeType: ExpressionType.Divide, Left: not ConstantExpression, Right: ConstantExpression { Value: double divisor } divisorNode } quotient
            || !(divisor < 0) || !double.IsFinite(divisor)
            || !IsOrdinaryBinaryArithmetic(quotient) || quotient.Type != typeof(double)
            || !IsPlainDividend(quotient.Left, 4)
            || !TryNegateConstant(divisorNode, out ConstantExpression? positive))
        {
            return false;
        }

        folded = quotient.Update(quotient.Left, quotient.Conversion, positive);
        return true;
    }

    /// <summary>
    /// The sign of a negative inverted coefficient of a normal form cancelled with another sign of the form (M3, P2): with a negative direct
    /// coefficient (<c>(-3 * x) / -2</c> is rebuilt as <c>(3 * x) / 2</c>) or with the negation of the form (<c>(-x) / -2</c> is <c>x / 2</c>),
    /// the same value bit for bit (see the remarks of the class). A lone sign stays: writing <c>x / -2</c> as <c>-(x / 2)</c> would add a
    /// node and, in a sum, an operation (<c>z + (0 - (x / 2))</c>, review of #746). Only a coefficient written outside its quotient takes a lone
    /// sign, since no node is added: <c>2 * (z / (-2 * x))</c> is <c>-2 * (z / (2 * x))</c>, whose sign a sum reads.
    /// </summary>
    /// <param name="direct">The direct coefficient; made positive when it cancels the sign.</param>
    /// <param name="inverse">The inverted coefficient; made positive when its sign is cancelled.</param>
    /// <param name="negated">The sign of the form; cleared when it cancels the sign.</param>
    /// <param name="symbolicQuotient">Whether both sides hold symbolic factors, so a direct coefficient other than 1 is written outside.</param>
    private static void CancelDenominatorSign(ref double direct, ref double inverse, ref bool negated, bool symbolicQuotient)
    {
        if (t_canonicalSignConventionDisabled || DualSignConventionDisabled || !(inverse < 0) || !double.IsFinite(inverse)) return;
        if (direct < 0 && double.IsFinite(direct)) direct = -direct;
        else if (negated) negated = false;
        else if (symbolicQuotient && direct != 1 && double.IsFinite(direct)) direct = -direct;
        else return;
        inverse = -inverse;
    }

    /// <summary>
    /// Whether a dividend is a plain monomial for the P2 fold: a parameter, a finite non-zero constant, or an ordinary product or power of
    /// such (at most <paramref name="depth"/> levels), a call or a sum (review of #746: <c>-(sin(x) / -2)</c> is <c>sin(x) / 2</c>, as
    /// <c>(-sin(x)) / -2</c>; neither is read further). A dividend holding a division (<c>(x / 0) / -2</c>) is a special-constant form the
    /// canonical sums keep as <c>0 - q</c>; folding its negation here would only be reached at the next call (§45).
    /// </summary>
    /// <param name="dividend">The dividend.</param>
    /// <param name="depth">The levels left.</param>
    /// <returns><see langword="true"/> for a plain monomial.</returns>
    private static bool IsPlainDividend(Expression dividend, int depth) => dividend switch
    {
        ParameterExpression or MethodCallExpression => true,
        BinaryExpression { NodeType: ExpressionType.Add or ExpressionType.Subtract } sum => IsOrdinaryBinaryArithmetic(sum),
        ConstantExpression { Value: double value } => double.IsFinite(value) && value != 0,
        BinaryExpression { NodeType: ExpressionType.Multiply or ExpressionType.Power } binary when depth > 0 && IsOrdinaryBinaryArithmetic(binary)
            => IsPlainDividend(binary.Left, depth - 1) && IsPlainDividend(binary.Right, depth - 1),
        _ => false,
    };
}