using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// Mission M3 — canonical forms (<c>docs/expressions/SimplifierFlatten.md</c> §45): one sign convention for the lone products and
/// quotients (L-11, P2). The sign is analytical while a chain is normalized (<see cref="MultiplicativeNormalForm.Negated"/>, the sign of
/// the coefficients, the magnitude index of the additive analysis); at the reconstruction two signs cancel, and a lone sign is carried by
/// the constant of the product or quotient when there is one (the owner's decision, §45.1): <c>-(4)</c> is <c>-4</c>, <c>-(4 * x)</c> is
/// <c>-4 * x</c>. The convention removes signs, it never adds a node to move one.
/// </summary>
/// <remarks>
/// <para>
/// <b>The convention.</b> <c>(-2) * (-x)</c> and <c>-(-2 * x)</c> give <c>2 * x</c> (was <c>-(-2 * x)</c>); <c>(-x) / -2</c> and
/// <c>-(x / -2)</c> give <c>x / 2</c>; <c>(-3 * x) / -2</c> gives <c>(3 * x) / 2</c> and <c>-3 / (-2 * x)</c> gives <c>3 / (2 * x)</c>.
/// A lone sign: <c>-(4 * x)</c> gives <c>-4 * x</c>, <c>-(x / 2)</c> gives <c>x / -2</c>, <c>-(3 / x)</c> gives <c>-3 / x</c>,
/// <c>-((3 * x) / 2)</c> gives <c>(-3 * x) / 2</c> and <c>-(y / (2 * x))</c> gives <c>y / (-2 * x)</c>, alone and as a term of a sum. Without a
/// constant the negation keeps its place: <c>(-x) / y</c> and <c>x / (-y)</c> give <c>-(x / y)</c>.
/// </para>
/// <para>
/// <b>Exactness.</b> The negation is exact and the IEEE-754 multiplication and division are symmetric in the sign of each operand, so
/// <c>-(c * t)</c>, <c>(-c) * t</c>, <c>-(t / c)</c> and <c>t / (-c)</c> are bit for bit the same value for every <c>t</c> (signed zeros
/// and infinities included; only the sign bit of a <c>NaN</c> may differ, which no comparison observes); in the wrapping integral
/// arithmetic the product identity holds modulo 2^n. An integral division truncates toward zero, so <c>-(t / c)</c> is <c>t / (-c)</c> and
/// <c>-(c / t)</c> is <c>(-c) / t</c> for every constant but the least value of the type, and a divisor of magnitude one is left alone
/// (<c>t / -1</c> overflows); the sign never enters a symbolic product of an integral quotient, which may wrap to the least value, its own
/// opposite. Nothing is evaluated, moved or merged: the reconstruction only chooses where the sign
/// is written.
/// </para>
/// <para>
/// <b>Switches.</b> <see cref="CanonicalSignConventionDisabled"/> restores the reconstruction of <c>master</c> <c>79c946b9</c>,
/// <see cref="ConstantSignCarryDisabled"/> the one of <c>e2fe7659</c>, where a lone sign kept its place.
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

    /// <summary>Backing field of <see cref="ConstantSignCarryDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_constantSignCarryDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether a constant takes only a sign that cancels its own, a lone negation staying a node
    /// (<c>-(4 * x)</c>, <c>-(x / 2)</c>, <c>-(3 / x)</c>): the convention before the owner's decision of §45.1. Audits and tests only;
    /// <see langword="false"/> by default. No effect while <see cref="CanonicalSignConventionDisabled"/> is set.
    /// </summary>
    internal static bool ConstantSignCarryDisabled
    {
        get => t_constantSignCarryDisabled;
        set => t_constantSignCarryDisabled = value;
    }

    /// <summary>
    /// The negation of a product <c>c * t</c> or of a quotient holding a constant (<see cref="TryCancelDivisorSign"/>), written in that
    /// constant (M3, §45.1): <c>(-c) * t</c>, <c>t / (-c)</c>, <c>(-c) / t</c>.
    /// </summary>
    /// <param name="operand">The operand of the negation.</param>
    /// <param name="folded">Receives the product or quotient with the positive constant, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the sign was carried by the coefficient.</returns>
    /// <remarks>
    /// Only an ordinary operator (<see cref="IsOrdinaryBinaryArithmetic(BinaryExpression)"/>: no user, lifted or checked operator) of the
    /// constant's type and a constant <see cref="TryReadSignCarrier"/> admits (a <c>NaN</c> or infinite coefficient keeps the negation, left
    /// to the policies of the special constants); a quotient of two constants folds elsewhere. Type tests and runtime reflection objects only; a dividend is read down to four
    /// levels (<see cref="IsPlainDividend"/>).
    /// </remarks>
    private static bool TryCarrySignByCoefficient(Expression operand, [NotNullWhen(true)] out Expression? folded)
    {
        folded = null;
        if (t_canonicalSignConventionDisabled || DualSignConventionDisabled) return false;

        // P2: -(x / -2) is x / 2; §45.1: -(x / 2) is x / -2 and -(3 / x) is -3 / x.
        if (TryCancelDivisorSign(operand, out folded)) return true;

        if (operand is not BinaryExpression { NodeType: ExpressionType.Multiply, Left: ConstantExpression coefficient } binary) return false;
        if (!IsOrdinaryBinaryArithmetic(binary) || !ReferenceEquals(binary.Type, coefficient.Type)) return false;
        // A coefficient of either sign takes the negation: one node fewer (§45.1). Before that decision only a negative one did, and no
        // decimal nor short one.
        if (!TryReadSignCarrier(coefficient, out bool negative, out _)) return false;
        if (!(negative && coefficient.Value is not (decimal or short)) && !CarriesLoneSigns) return false;
        if (!TryNegateConstant(coefficient, out ConstantExpression? negated)) return false;
        folded = binary.Update(negated, binary.Conversion, binary.Right);
        return true;
    }

    /// <summary>
    /// The opposite of a quotient holding a constant, written in that constant: a sign it already holds is cancelled first (P2:
    /// <c>-(x / -2)</c> is <c>x / 2</c>), then the constant of the dividend takes the sign, else the one of the divisor. Used for a negation and for a subtracted term of a canonical sum (<see cref="NormalizeSubtractedCoefficients"/>:
    /// <c>z - (x / -2)</c> is <c>z + (x / 2)</c>), so both write the same form at the same call.
    /// </summary>
    /// <param name="operand">The quotient.</param>
    /// <param name="folded">Receives the opposite quotient, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> for such a quotient, while the convention is on.</returns>
    private static bool TryCancelDivisorSign(Expression operand, [NotNullWhen(true)] out Expression? folded)
    {
        folded = null;
        if (t_canonicalSignConventionDisabled || DualSignConventionDisabled) return false;
        if (operand is not BinaryExpression { NodeType: ExpressionType.Divide } quotient || !IsOrdinaryBinaryArithmetic(quotient)) return false;
        if (quotient.Left is ConstantExpression dividend)
        {
            // -(3 / x) is -3 / x, and -(3 / (-2 * x)) is 3 / (2 * x): a sign the divisor carries is cancelled first.
            if (quotient.Right is ConstantExpression || !TryReadSignCarrier(dividend, out bool negativeDividend, out _) || !CarriesLoneSigns) return false;
            if (!negativeDividend && !IsSignedIntegral(quotient.Type) && TryNegateLeadingCoefficient(quotient.Right, onlyNegative: true, out Expression? divisorProduct))
            {
                folded = quotient.Update(quotient.Left, quotient.Conversion, divisorProduct);
                return true;
            }

            if (!TryNegateConstant(dividend, out ConstantExpression? opposite)) return false;
            folded = quotient.Update(opposite, quotient.Conversion, quotient.Right);
            return true;
        }

        if (quotient.Right is BinaryExpression)
        {
            // -(w / (-2 * x)) is w / (2 * x), and a lone sign goes to the only constant: -(w / (2 * x)) is w / (-2 * x).
            if (IsSignedIntegral(quotient.Type) || !CarriesLoneSigns || !IsPlainDividend(quotient.Left, 4)) return false;
            Expression numerator = quotient.Left, denominator = quotient.Right;
            if (TryNegateLeadingCoefficient(quotient.Right, onlyNegative: true, out Expression? cancelled)) denominator = cancelled;
            else if (TryNegateLeadingCoefficient(quotient.Left, onlyNegative: false, out Expression? carried)) numerator = carried;
            else if (TryNegateLeadingCoefficient(quotient.Right, onlyNegative: false, out carried)) denominator = carried;
            else return false;
            folded = quotient.Update(numerator, quotient.Conversion, denominator);
            return true;
        }

        if (quotient.Right is not ConstantExpression divisor || !TryReadSignCarrier(divisor, out bool negative, out bool unit)) return false;
        // Only a double quotient was read before the decision of §45.1. A unit divisor is dropped by its own rule, and an integral one would
        // turn int.MinValue / 1 into an overflow.
        bool historical = negative && quotient.Type == typeof(double);
        if (unit && !historical || !IsPlainDividend(quotient.Left, 4) || !historical && !CarriesLoneSigns) return false;

        // The leading coefficient of the dividend takes a lone sign first: -((3 * x) / 2) is (-3 * x) / 2, the form of the normal form.
        // Not for an integral type: 3 * x may wrap to the least value, its own opposite, and the two quotients would differ.
        if (!negative && !IsSignedIntegral(quotient.Type) && TryNegateLeadingCoefficient(quotient.Left, onlyNegative: false, out Expression? product))
        {
            folded = quotient.Update(product, quotient.Conversion, quotient.Right);
            return true;
        }

        if (!TryNegateConstant(divisor, out ConstantExpression? positive)) return false;
        folded = quotient.Update(quotient.Left, quotient.Conversion, positive);
        return true;
    }

    /// <summary>
    /// Gets whether a constant takes a lone sign: not under <see cref="ConstantSignCarryDisabled"/>, nor in an operation that can run user
    /// code its policy reaches, which keeps the historical forms, hence the historical user calls, as the DUAL convention does
    /// (<see cref="NormalizeSubtractedCoefficients"/>): both write the same form of a value in every operation. Nor in the operation of a
    /// derived simplifier, whose sums keep their historical form (<see cref="MergesMonomials"/>).
    /// </summary>
    private static bool CarriesLoneSigns
        => !t_constantSignCarryDisabled
            && ExpressionResourceBudget.ActiveSession?.Owner is not ExpressionSimplifier { MergesMonomials: false }
            && !ExpressionResourceBudget.UserCodeReachable;

    /// <summary>
    /// Writes the sign of the subtracted pinned products and quotients in their constant: <c>-(4 / i)</c> and <c>a - (4 / i)</c> hold the same
    /// term <c>-4 / i</c> (integral division). Each term is evaluated once, at the same place, with the same exceptions.
    /// </summary>
    /// <param name="pinned">The pinned signed terms, updated in place.</param>
    /// <remarks>The nodes are recognized by type tests before any property is read; an opaque term keeps its sign.</remarks>
    private static void CarryPinnedSigns(List<(Expression Term, bool IsNegative)> pinned)
    {
        if (t_constantSignCarryDisabled) return;
        for (int index = 0; index < pinned.Count; index++)
        {
            if (pinned[index] is (BinaryExpression term, true) && TryCarrySignByCoefficient(term, out Expression? carried)) pinned[index] = (carried, false);
        }
    }

    /// <summary>Negates the constant on the left of an ordinary product: <c>3 * x</c> gives <c>-3 * x</c>.</summary>
    /// <param name="operand">The candidate product.</param>
    /// <param name="onlyNegative">Whether only a negative constant is negated.</param>
    /// <param name="negated">Receives the product, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when it was built.</returns>
    private static bool TryNegateLeadingCoefficient(Expression operand, bool onlyNegative, [NotNullWhen(true)] out Expression? negated)
    {
        negated = null;
        if (operand is not BinaryExpression { NodeType: ExpressionType.Multiply, Left: ConstantExpression leading } product || !IsOrdinaryBinaryArithmetic(product)) return false;
        if (!TryReadSignCarrier(leading, out bool negative, out _) || (onlyNegative && !negative) || !TryNegateConstant(leading, out ConstantExpression? opposite)) return false;
        negated = product.Update(opposite, product.Conversion, product.Right);
        return true;
    }

    /// <summary>
    /// Whether a constant can take the sign of its product or quotient: a finite non-zero <see cref="double"/> or <see cref="float"/>, a
    /// non-zero <see cref="decimal"/>, or a non-zero signed integer other than the least value of its type, whose negation wraps.
    /// </summary>
    /// <param name="constant">The constant.</param>
    /// <param name="negative">Receives whether it is negative.</param>
    /// <param name="unit">Receives whether its magnitude is one.</param>
    /// <returns><see langword="true"/> when its negation is exact.</returns>
    private static bool TryReadSignCarrier(ConstantExpression constant, out bool negative, out bool unit)
    {
        (bool admitted, negative, unit) = constant.Value switch
        {
            double value => (double.IsFinite(value) && value != 0, value < 0, value is 1 or -1),
            float value => (float.IsFinite(value) && value != 0, value < 0, value is 1 or -1),
            decimal value => (value != 0, value < 0, value is 1 or -1),
            int value => (value != 0 && value != int.MinValue, value < 0, value is 1 or -1),
            long value => (value != 0 && value != long.MinValue, value < 0, value is 1 or -1),
            short value => (value != 0 && value != short.MinValue, value < 0, value is 1 or -1),
            _ => (false, false, false),
        };
        return admitted;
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
        ConstantExpression constant => TryReadSignCarrier(constant, out _, out _),
        BinaryExpression { NodeType: ExpressionType.Multiply or ExpressionType.Power } binary when depth > 0 && IsOrdinaryBinaryArithmetic(binary)
            => IsPlainDividend(binary.Left, depth - 1) && IsPlainDividend(binary.Right, depth - 1),
        _ => false,
    };
}