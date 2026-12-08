using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// The binary factoring of two products whose admitted direct coefficients are opposite (mission SIGN-P1,
/// <c>docs/expressions/SimplifierFlatten.md</c> §33): <c>(-c * u) + (c * v)</c> meets the factoring of <c>(c * v) - (c * u)</c>.
/// EXPERIMENTAL BRANCH: the variants REF, A, B, C and the widened <c>TryAddOppositeProduct</c> (W) behind audit switches.
/// </summary>
public partial class ExpressionSimplifier
{
    /// <summary>Backing field of <see cref="OppositeCoefficientVariant"/>.</summary>
    [ThreadStatic]
    private static string? t_oppositeCoefficientVariant;

    /// <summary>Backing field of <see cref="OppositeProductWidened"/>.</summary>
    [ThreadStatic]
    private static bool t_oppositeProductWidened;

    /// <summary>
    /// Audit only: the variant of the recognition, <see langword="null"/> (REF, <c>master</c>), <c>A</c> (before the historical
    /// comparisons), <c>B</c> (after them, residual), <c>C</c> (residual, through the historical difference).
    /// </summary>
    internal static string? OppositeCoefficientVariant
    {
        get => t_oppositeCoefficientVariant;
        set => t_oppositeCoefficientVariant = value;
    }

    /// <summary>Audit only: whether <see cref="TryAddOppositeProduct"/> also builds the dual sum of a pair of equal coefficients.</summary>
    internal static bool OppositeProductWidened
    {
        get => t_oppositeProductWidened;
        set => t_oppositeProductWidened = value;
    }

    /// <summary>
    /// Recognizes two ordinary products whose admitted direct coefficients are opposite and builds the factored product.
    /// </summary>
    /// <param name="left">The left operand of the sum, prepared.</param>
    /// <param name="right">The right operand of the sum, prepared.</param>
    /// <param name="factored">Receives the factored product.</param>
    /// <returns><see langword="true"/> when <paramref name="factored"/> was built.</returns>
    private bool TryFactorOppositeCoefficients(Expression left, Expression right, [NotNullWhen(true)] out Expression? factored)
    {
        factored = null;
        if (t_dualSignConventionDisabled || !StabilizesRebuiltForms) return false;
        if (!TryFindOppositeCoefficients(left, right, out Expression? positiveFactor, out Expression? negativeFactor, out ConstantExpression? positiveCoefficient, out bool negativeOnLeft, out bool positiveFirst)) return false;

        SimplificationMetadataStatistics? statistics = t_metadataStatistics;
        if (ExpressionResourceBudget.UserCodeReachable)
        {
            if (statistics is not null) statistics.OppositeCoefficientSuspensions++;
            return false;
        }

        if (statistics is not null) statistics.OppositeCoefficientFactorings++;
        if (t_oppositeCoefficientVariant == "C")
        {
            // Control: the historical difference (c * v) - (c * u), transformed from the prepared positive product.
            var positive = (BinaryExpression)(positiveFirst ? left : right);
            BinaryExpression rebuilt = negativeOnLeft ? Expression.Multiply(positiveCoefficient, negativeFactor) : Expression.Multiply(negativeFactor, positiveCoefficient);
            BinaryExpression difference = Expression.Subtract(positive, rebuilt);
            factored = TransformCoreWithPreparedOperands(difference, positive, PrepareExpression(rebuilt));
            return true;
        }

        factored = BuildOrientedFactoredProduct(ExpressionType.Subtract, positiveFactor, negativeFactor, positiveCoefficient);
        return true;
    }

    /// <summary>
    /// Finds, in two operands, two ordinary products with admitted direct coefficients of one type that are exact opposites
    /// (<see cref="TryFindDualCoefficient"/>, <see cref="AreOppositeDualCoefficients"/>), and gives the factor of the product with
    /// the positive coefficient, the factor of the other one and the positive coefficient.
    /// </summary>
    private static bool TryFindOppositeCoefficients(
        Expression left,
        Expression right,
        [NotNullWhen(true)] out Expression? positiveFactor,
        [NotNullWhen(true)] out Expression? negativeFactor,
        [NotNullWhen(true)] out ConstantExpression? positiveCoefficient,
        out bool negativeOnLeft,
        out bool positiveFirst)
    {
        positiveFactor = null;
        negativeFactor = null;
        positiveCoefficient = null;
        negativeOnLeft = false;
        positiveFirst = false;
        if (!TryFindDualCoefficient(left, out BinaryExpression? leftProduct, out bool leftOnLeft, out ConstantExpression? leftCoefficient)) return false;
        if (!TryFindDualCoefficient(right, out BinaryExpression? rightProduct, out bool rightOnLeft, out ConstantExpression? rightCoefficient)) return false;
        if (!AreOppositeDualCoefficients(leftCoefficient, rightCoefficient)) return false;

        Expression leftFactor = leftOnLeft ? leftProduct.Right : leftProduct.Left;
        Expression rightFactor = rightOnLeft ? rightProduct.Right : rightProduct.Left;

        // A product of two constants is a constant pair some fold declined (S5A-04): it is never factored here.
        if (leftFactor is ConstantExpression || rightFactor is ConstantExpression) return false;

        // Two products of one logical sum factor in both orientations are F3's (MergeOppositeFactorProducts), whose merge the
        // canonicalization makes once the rule declines: (-2 * (x - y)) + (2 * (y - x)) gives 4 * (y - x) there in one call.
        if (!t_p1F3GuardOff && IsRelatedSumFactorPair(left, right)) return false;

        positiveFirst = !IsNegativeDualCoefficient(leftCoefficient);
        (positiveFactor, negativeFactor, positiveCoefficient, negativeOnLeft) = positiveFirst
            ? (leftFactor, rightFactor, leftCoefficient, rightOnLeft)
            : (rightFactor, leftFactor, rightCoefficient, leftOnLeft);
        return true;
    }

    /// <summary>
    /// Determines whether two admitted coefficients (<see cref="IsDualCoefficient"/>) of one declared type are exact opposites.
    /// </summary>
    private static bool AreOppositeDualCoefficients(ConstantExpression x, ConstantExpression y)
        => x.Type == y.Type && (x.Value, y.Value) switch
        {
            (int a, int b) => a == -b,
            (long a, long b) => a == -b,
            (short a, short b) => a == -b,
            (double a, double b) => a == -b,
            (float a, float b) => a == -b,
            _ => false,
        };

    /// <summary>Audit only: switches the F3 guard off.</summary>
    [ThreadStatic]
    private static bool t_p1F3GuardOff;

    /// <summary>Audit only: switches the F3 guard off.</summary>
    internal static bool OppositeCoefficientF3GuardOff
    {
        get => t_p1F3GuardOff;
        set => t_p1F3GuardOff = value;
    }

    /// <summary>Audit only: switches the pre-test extension off.</summary>
    [ThreadStatic]
    private static bool t_p1PretestOff;

    /// <summary>Audit only: switches the pre-test extension off.</summary>
    internal static bool OppositeCoefficientPretestOff
    {
        get => t_p1PretestOff;
        set => t_p1PretestOff = value;
    }

    /// <summary>
    /// Whether two terms are products of one sum factor that F3 relates (<see cref="SumRelation.Same"/> or
    /// <see cref="SumRelation.Opposite"/>): the same recognition, the same other factors, the same relation of the sums.
    /// </summary>
    private static bool IsRelatedSumFactorPair(Expression left, Expression right)
    {
        if (!HoldsSumFactor(left) || !HoldsSumFactor(right)) return false;
        if (!TryRecognizeOppositeCandidate(left, 0, left.Type, out OppositeCandidate? first) || !TryRecognizeOppositeCandidate(right, 1, right.Type, out OppositeCandidate? second)) return false;
        if (!HaveSameFactors(first.Rest, second.Rest)) return false;
        return IsAdmissibleSum(first) && IsAdmissibleSum(second) && RelateSums(first, second) != SumRelation.Different;
    }

    /// <summary>
    /// The pre-test of the binary finishing for the opposite coefficients (mission B, <see cref="SharesBinaryFactor"/>): whether
    /// two additive operands are products with opposite admitted direct coefficients, the pair the next call factors.
    /// </summary>
    private static bool HasOppositeCoefficients(Expression left, Expression right)
        => t_oppositeCoefficientVariant is not null && !t_p1PretestOff && !t_dualSignConventionDisabled && TryFindOppositeCoefficients(left, right, out _, out _, out _, out _, out _);
}
