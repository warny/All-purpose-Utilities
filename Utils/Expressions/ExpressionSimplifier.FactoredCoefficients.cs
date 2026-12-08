using System;
using System.Linq.Expressions;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// The finishing of the coefficient a binary factoring builds (mission SIGN-P3, <c>docs/expressions/SimplifierFlatten.md</c> §34):
/// when the two coefficients of <c>(c * u) op (c * v)</c> are themselves products with a common factor, that factor is extracted
/// in the same call instead of being left to the next one.
/// </summary>
public partial class ExpressionSimplifier
{
    /// <summary>Backing field of <see cref="FactoredCoefficientExtractionDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_factoredCoefficientExtractionDisabled;

    /// <summary>Backing field of <see cref="FactoredCoefficientExtractionVariant"/> (audits only).</summary>
    [ThreadStatic]
    private static int t_factoredCoefficientExtractionVariant;

    /// <summary>The depth of the extractions running on this thread (<see cref="TryExtractCoefficientFactor"/>).</summary>
    [ThreadStatic]
    private static int t_coefficientExtractionDepth;

    /// <summary>
    /// Gets or sets, for this thread, whether the coefficient of a binary factoring is built as on <c>master</c> <c>03234a6b</c>
    /// (no extraction of a further common factor). Audits and tests only. <see langword="false"/> by default.
    /// </summary>
    internal static bool FactoredCoefficientExtractionDisabled
    {
        get => t_factoredCoefficientExtractionDisabled;
        set => t_factoredCoefficientExtractionDisabled = value;
    }

    /// <summary>
    /// Gets or sets, for this thread, the experimental variant of the extraction (audits only): <c>0</c> the integrated one,
    /// other values select the variants of §34 measured by the harness.
    /// </summary>
    internal static int FactoredCoefficientExtractionVariant
    {
        get => t_factoredCoefficientExtractionVariant;
        set => t_factoredCoefficientExtractionVariant = value;
    }

    /// <summary>The number of nested extractions one factoring may run (<see cref="TryExtractCoefficientFactor"/>).</summary>
    internal const int CoefficientExtractionDepth = 4;

    /// <summary>
    /// Extracts a further common factor from the coefficient <c>left op right</c> of a binary factoring, as the next call factored
    /// it, or returns <see langword="null"/>.
    /// </summary>
    /// <param name="nodeType"><see cref="ExpressionType.Add"/> or <see cref="ExpressionType.Subtract"/>.</param>
    /// <param name="left">The left coefficient, a prepared operand of the rule (or a part of one).</param>
    /// <param name="right">The right coefficient.</param>
    /// <returns>The factored coefficient, or <see langword="null"/> when nothing is extracted.</returns>
    private Expression? TryExtractCoefficientFactor(ExpressionType nodeType, Expression left, Expression right)
    {
        if (t_factoredCoefficientExtractionDisabled || !StabilizesRebuiltForms || !MergesMonomials) return null;
        int variant = t_factoredCoefficientExtractionVariant;
        if (variant == 3) return null;
        int maxDepth = variant == 1 ? 1 : CoefficientExtractionDepth;
        if (t_coefficientExtractionDepth >= maxDepth) return null;
        // Variants Caug and CN: a coefficient negated by the orientation F, -(u) - v, is -(u + v).
        if (variant is 2 or 6 && nodeType == ExpressionType.Subtract && left is UnaryExpression negation && IsOrdinaryUnaryNegate(negation))
        {
            return TryExtractCoefficientFactor(ExpressionType.Add, negation.Operand, right) is { } sum ? BuildNegation(sum) : null;
        }

        if (!IsExtractionCandidate(left, right, variant == 2)) return null;

        SimplificationMetadataStatistics? statistics = t_metadataStatistics;
        if (statistics is not null) statistics.CoefficientExtractionAttempts++;
        if (ExpressionResourceBudget.UserCodeReachable)
        {
            if (statistics is not null) statistics.CoefficientExtractionSuspensions++;
            return null;
        }

        BinaryExpression node = nodeType == ExpressionType.Add ? Expression.Add(left, right) : Expression.Subtract(left, right);
        Expression? result;
        t_coefficientExtractionDepth++;
        try
        {
            result = variant == 4 ? ExtractByComparisons(nodeType, left, right)
                : nodeType == ExpressionType.Add ? AdditionOfEqualsElements(node, left, right) : SubstractionOfEqualsElements(node, left, right);
        }
        finally
        {
            t_coefficientExtractionDepth--;
        }

        if (statistics is not null)
        {
            if (result is null) statistics.CoefficientExtractionRefusals++;
            else statistics.CoefficientExtractions++;
        }

        return result;
    }

    /// <summary>
    /// The admission of <see cref="TryExtractCoefficientFactor"/>, by type tests only: two coefficients of one numeric type, both
    /// ordinary products (or, when <paramref name="augmented"/>, one of them a parameter).
    /// </summary>
    /// <param name="left">The left coefficient.</param>
    /// <param name="right">The right coefficient.</param>
    /// <param name="augmented">Whether a parameter is admitted on one side.</param>
    /// <returns><see langword="true"/> for an admitted pair.</returns>
    private static bool IsExtractionCandidate(Expression left, Expression right, bool augmented)
    {
        if (left.Type != right.Type || !IsInertArithmeticType(left.Type)) return false;
        bool leftProduct = IsOrdinaryProduct(left);
        bool rightProduct = IsOrdinaryProduct(right);
        if (leftProduct && rightProduct) return true;
        if (!augmented) return false;
        return leftProduct || rightProduct;
    }

    /// <summary>
    /// Variant B (audits only): the comparison sequence of the factoring rules on two products, without their other paths (no
    /// opposite coefficients, no doubled product, no cancellation); the residual pair goes through
    /// <see cref="BuildOrientedFactoredProduct"/>.
    /// </summary>
    /// <param name="nodeType"><see cref="ExpressionType.Add"/> or <see cref="ExpressionType.Subtract"/>.</param>
    /// <param name="left">The left coefficient, an ordinary product.</param>
    /// <param name="right">The right coefficient, an ordinary product.</param>
    /// <returns>The factored coefficient, or <see langword="null"/>.</returns>
    private Expression? ExtractByComparisons(ExpressionType nodeType, Expression left, Expression right)
    {
        if (left is not BinaryExpression leftProduct || right is not BinaryExpression rightProduct) return null;
        Expression leftleft = leftProduct.Left, leftright = leftProduct.Right, rightleft = rightProduct.Left, rightright = rightProduct.Right;
        var probe = new FactorEqualityProbe();
        if (probe.Equals(leftleft, rightleft) && !probe.Equals(leftright, rightright))
        {
            Utils.Objects.ObjectUtils.Swap(ref leftleft, ref leftright);
            Utils.Objects.ObjectUtils.Swap(ref rightleft, ref rightright);
        }
        else if (probe.Equals(leftleft, rightright)) Utils.Objects.ObjectUtils.Swap(ref leftleft, ref leftright);
        else if (probe.Equals(leftright, rightleft)) Utils.Objects.ObjectUtils.Swap(ref rightleft, ref rightright);
        else if (!probe.Equals(leftright, rightright)) return null;
        return BuildOrientedFactoredProduct(nodeType, leftleft, rightleft, leftright);
    }

    /// <summary>
    /// Variant A (audits only): <see cref="HasFewCoefficientTerms(Expression, Expression, out int, out bool)"/> through additions,
    /// subtractions and negations.
    /// </summary>
    /// <param name="left">The left coefficient.</param>
    /// <param name="right">The right coefficient.</param>
    /// <param name="hasProducts">Receives whether a term is a product or a quotient.</param>
    /// <returns><see langword="true"/> when the coefficient holds at most <see cref="FinishedCoefficientTerms"/> atomic terms.</returns>
    private static bool HasFewSignedCoefficientTerms(Expression left, Expression right, out bool hasProducts)
    {
        hasProducts = false;
        var stack = new CoefficientWalkStack();
        int count = 0, visited = 0, terms = 0;
        stack[count++] = right;
        stack[count++] = left;
        while (count > 0)
        {
            Expression node = stack[--count]!;
            stack[count] = null;
            if (visited++ == CoefficientWalkNodes) return false;
            if (node is BinaryExpression { NodeType: ExpressionType.Add or ExpressionType.Subtract } binary && IsOrdinaryBinaryArithmetic(binary))
            {
                if (count + 2 > CoefficientWalkNodes + 2) return false;
                stack[count++] = binary.Right;
                stack[count++] = binary.Left;
                continue;
            }

            if (node is UnaryExpression unary && IsOrdinaryUnaryNegate(unary))
            {
                stack[count++] = unary.Operand;
                continue;
            }

            if (++terms > FinishedCoefficientTerms || !IsAtomicCoefficientTerm(node, AtomicTermDepth)) return false;
            hasProducts |= node is BinaryExpression;
        }

        return true;
    }

    /// <summary>Whether <paramref name="expression"/> is an ordinary <c>Multiply</c> node, by type tests first.</summary>
    /// <param name="expression">A coefficient.</param>
    /// <returns><see langword="true"/> for an ordinary product.</returns>
    private static bool IsOrdinaryProduct(Expression expression)
        => expression is BinaryExpression { NodeType: ExpressionType.Multiply } product && IsOrdinaryBinaryArithmetic(product);
}
