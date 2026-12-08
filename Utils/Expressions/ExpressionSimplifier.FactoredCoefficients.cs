using System;
using System.Linq.Expressions;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// The finishing of the coefficient a binary factoring builds (mission SIGN-P3, <c>docs/expressions/SimplifierFlatten.md</c> §34):
/// when the two coefficients of <c>(c * u) op (c * v)</c> share a factor (one of them at least a product), the factoring rule that the next
/// call applied to <c>u op v</c> is applied in the same call, on the prepared coefficients.
/// </summary>
public partial class ExpressionSimplifier
{
    /// <summary>Backing field of <see cref="FactoredCoefficientExtractionDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_factoredCoefficientExtractionDisabled;

    /// <summary>The number of extractions running on this thread (<see cref="TryExtractCoefficientFactor"/>).</summary>
    [ThreadStatic]
    private static int t_coefficientExtractionDepth;

    /// <summary>
    /// Gets or sets, for this thread, whether the coefficient of a binary factoring is built as on <c>master</c> <c>03234a6b</c>,
    /// without extracting a further common factor (the engine before mission SIGN-P3). Audits and tests only, so that the reference
    /// stays measurable; it is not an option of the engine. <see langword="false"/> by default.
    /// </summary>
    internal static bool FactoredCoefficientExtractionDisabled
    {
        get => t_factoredCoefficientExtractionDisabled;
        set => t_factoredCoefficientExtractionDisabled = value;
    }

    /// <summary>
    /// The number of nested extractions one factoring may run (<see cref="TryExtractCoefficientFactor"/>): a product of more nested
    /// common factors keeps its deeper factorings for the next call.
    /// </summary>
    internal const int CoefficientExtractionDepth = 4;

    /// <summary>
    /// Factors the coefficient <c>left op right</c> of a binary factoring by the rule the next call applied to it, when both
    /// coefficients is an ordinary product and the pair is small, or returns <see langword="null"/>.
    /// </summary>
    /// <param name="nodeType"><see cref="ExpressionType.Add"/> or <see cref="ExpressionType.Subtract"/>.</param>
    /// <param name="left">The left coefficient, a part of a prepared operand of the rule.</param>
    /// <param name="right">The right coefficient.</param>
    /// <returns>The factored coefficient, or <see langword="null"/> when the rule finds no common factor.</returns>
    /// <remarks>
    /// <para>
    /// <b>Why.</b> <see cref="AdditionOfEqualsElements"/> and <see cref="SubstractionOfEqualsElements"/> extract one common factor and
    /// leave the coefficient <c>u op v</c> to <see cref="BuildFactoredProduct"/>, which folds, canonicalizes (K: the common factors of an
    /// added coefficient of at most <see cref="FinishedCoefficientTerms"/> atomic terms only) or aggregates it. Two products whose
    /// further common factor holds a sum or a quotient, or a difference of products, kept the factor for the next call:
    /// <c>2 * (z * (1 + x)) - 2 * (z * x)</c> gave <c>2 * ((0 - (z * x)) + (z * (1 + x)))</c>, then <c>2 * z</c> (P3-A, the limit
    /// <c>p1extra</c> n = 2 of mission SIGN-P1); <c>(2 * (y * A)) + (2 * (y * B))</c> gave <c>2 * ((y * A) + (y * B))</c>, then
    /// <c>2 * (y * (A + B))</c> (P3-B, nested#3713 under C2-F).
    /// </para>
    /// <para>
    /// <b>What.</b> The node <c>left op right</c> is built and handed to the factoring rule of its operator, called directly on the
    /// prepared coefficients: the comparisons, their priority, the opposite coefficients of SIGN-P1, the doubled product of S5A-05, the
    /// cancellation and the construction are those the next call ran on that node, with the same <see cref="FactorEqualityProbe"/>
    /// relation (the policy of the running operation, OCE-I). Nothing is prepared again, no rule is dispatched, and the operands keep
    /// their instances. The rule's result replaces the coefficient; <see cref="BuildFactoredProduct"/> then rebuilds the canonical
    /// product with the outer factor, as the next call rebuilt <c>factor * (u op v)</c>.
    /// </para>
    /// <para>
    /// <b>Progression and bounds.</b> At least one coefficient must be an ordinary product. The coefficients of the inner factoring
    /// are then a direct operand of that product, and either a direct operand of the other product or, for a term the rule augments,
    /// the constant <c>1</c> (whose own extraction the rule refuses, AUD-03: an augmented <c>1</c> is no product). The node count of
    /// the pair therefore strictly decreases at every level (a product loses at least its node and one operand, an augmented term of
    /// <c>k ≥ 1</c> nodes is replaced by one node), so a nested extraction never meets the same pair again, with no history and no
    /// loop. At most <see cref="CoefficientExtractionDepth"/> extractions are nested; each makes at most the five comparisons of the
    /// rule. The admission reads node types and the provenance of the operator (<see cref="IsOrdinaryBinaryArithmetic(BinaryExpression)"/>)
    /// before any comparison, so a pair without a product costs a few type tests and no traversal, and a pair with a product a walk of
    /// at most <see cref="ExtractionNodes"/> + 1 nodes (<see cref="HasFewExtractionNodes"/>): a larger pair keeps the historical
    /// coefficient, so the comparisons an extraction adds work on bounded operands and a coefficient growing level by level costs a
    /// constant per factoring. Then the user-code guard, then the F3 refusal, then the rule. A coefficient <c>-(u) - v</c> (the
    /// orientation F of a negative factor) is <c>-(u + v)</c>: <c>u + v</c> is extracted and negated (<see cref="BuildNegation"/>),
    /// as the canonicalization negates a coefficient whose terms are all subtracted.
    /// </para>
    /// <para>
    /// <b>Effects and policies.</b> The rules run only inside the effect gate (they are not audited rules), so the coefficients, parts
    /// of inert operands, are inert. Built-in type only (<see cref="StabilizesRebuiltForms"/> and <see cref="MergesMonomials"/>), and
    /// declined in an operation that can run user code (<see cref="ExpressionResourceBudget.UserCodeReachable"/>, the guard of DUAL,
    /// OCE-I and SIGN-P1), so an operation of the public comparer that can reach user code keeps the historical result and calls.
    /// </para>
    /// </remarks>
    private Expression? TryExtractCoefficientFactor(ExpressionType nodeType, Expression left, Expression right)
    {
        if (t_factoredCoefficientExtractionDisabled || !StabilizesRebuiltForms || !MergesMonomials) return null;
        if (t_coefficientExtractionDepth >= CoefficientExtractionDepth) return null;

        // The orientation F gives a negative factor's sum the coefficient -(u) - v (BuildOrientedFactoredProduct), which is -(u + v): the
        // next call met u + v, negated as a whole by the canonicalization (IsSubtractedCoefficient), and factored it there.
        if (nodeType == ExpressionType.Subtract && left is UnaryExpression negation && IsOrdinaryUnaryNegate(negation))
        {
            return TryExtractCoefficientFactor(ExpressionType.Add, negation.Operand, right) is { } sum ? BuildNegation(sum) : null;
        }

        if (!IsExtractionCandidate(left, right)) return null;

        SimplificationMetadataStatistics? statistics = t_metadataStatistics;
        if (statistics is not null) statistics.CoefficientExtractionAttempts++;
        if (ExpressionResourceBudget.UserCodeReachable)
        {
            if (statistics is not null) statistics.CoefficientExtractionSuspensions++;
            return null;
        }

        // Two products of one sum factor in both orientations are related by F3, which the next call merged in its canonicalization
        // ((y * (1 + x)) - (y * (-1 - x)) gave 4 * (y * (1 + x)) there, not the factoring of y): the pair keeps the historical path
        // (the refusal of SIGN-P1, conservative: a pair F3 does not merge keeps the result of master).
        if (IsRelatedSumFactorPair(left, right))
        {
            if (statistics is not null) statistics.CoefficientExtractionRefusals++;
            return null;
        }

        BinaryExpression node = nodeType == ExpressionType.Add ? Expression.Add(left, right) : Expression.Subtract(left, right);
        Expression? result;
        t_coefficientExtractionDepth++;
        try
        {
            result = nodeType == ExpressionType.Add ? AdditionOfEqualsElements(node, left, right) : SubstractionOfEqualsElements(node, left, right);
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
    /// The admission of <see cref="TryExtractCoefficientFactor"/>, by type tests only: two coefficients of one inert arithmetic type
    /// (<see cref="IsInertArithmeticType"/>: a primitive numeric type other than <see cref="decimal"/>, whose operators may throw on
    /// overflow), at least one of them an ordinary product. The other one may be any term: the rule augments it as <c>1 * t</c>, as
    /// the next call did, and refuses a term that is the constant <c>1</c> (AUD-03).
    /// </summary>
    /// <param name="left">The left coefficient.</param>
    /// <param name="right">The right coefficient.</param>
    /// <returns><see langword="true"/> for an admitted pair.</returns>
    private static bool IsExtractionCandidate(Expression left, Expression right)
        => left.Type == right.Type && IsInertArithmeticType(left.Type) && (IsOrdinaryProduct(left) || IsOrdinaryProduct(right))
            && HasFewExtractionNodes(left, right, out _);

    /// <summary>
    /// The largest number of nodes the two coefficients of an extraction may hold together (<see cref="HasFewExtractionNodes"/>).
    /// </summary>
    internal const int ExtractionNodes = CoefficientWalkNodes;

    /// <summary>
    /// Whether the coefficients <paramref name="left"/> and <paramref name="right"/> hold together at most
    /// <see cref="ExtractionNodes"/> nodes, counted without allocating and without reading any node that is not ordinary arithmetic.
    /// </summary>
    /// <param name="left">The left coefficient.</param>
    /// <param name="right">The right coefficient.</param>
    /// <param name="visited">Receives the number of nodes counted, never more than <see cref="ExtractionNodes"/> + 1.</param>
    /// <returns><see langword="true"/> for a pair small enough to be extracted.</returns>
    /// <remarks>
    /// <para>
    /// <b>Why.</b> The extraction compares the operands of the coefficients (at most five comparisons of the rule, each simplifying
    /// its candidates through the factor probe). On a chain whose factorings build a coefficient that grows level by level (the
    /// <c>p3grow</c> family: <c>2 * (y * (x1 + … + xk)) + 2 * (y * (1 + yk))</c> summed over k), every level compared the whole residual
    /// sum again, and the comparer simplifications of n = 32 went from 45,596 to 863,410 (measured). Bounded, the work an extraction
    /// adds is constant per factoring, as K bounds the canonicalization of a growing coefficient (§26.13); a larger pair keeps the
    /// historical coefficient, and the next call factors it as before.
    /// </para>
    /// <para>
    /// <b>Walk.</b> Iterative, over the fixed inline stack of K (<see cref="CoefficientWalkStack"/>): no allocation, no recursion. An
    /// ordinary arithmetic binary node (provenance first, <see cref="IsOrdinaryBinaryArithmetic(BinaryExpression)"/>) and an ordinary
    /// negation are counted and crossed; any other node (a parameter, a constant, a call, an extension) is counted as one leaf and
    /// never read. Every occurrence of a shared subtree is counted, as the comparisons would see it, and the walk stops at the first
    /// node past the bound, so a multiplicative or additive DAG costs at most <see cref="ExtractionNodes"/> + 1 visits.
    /// </para>
    /// </remarks>
    internal static bool HasFewExtractionNodes(Expression left, Expression right, out int visited)
    {
        visited = 0;
        var stack = new CoefficientWalkStack();
        int count = 0;
        stack[count++] = right;
        stack[count++] = left;
        while (count > 0)
        {
            Expression node = stack[--count]!;
            stack[count] = null;
            if (++visited > ExtractionNodes) return false;
            if (node is BinaryExpression binary && IsOrdinaryBinaryArithmetic(binary))
            {
                // Both operands wait on the stack; a pair past the bound is refused before the stack can overflow.
                if (count + 2 > CoefficientWalkNodes + 2) return false;
                stack[count++] = binary.Right;
                stack[count++] = binary.Left;
            }
            else if (node is UnaryExpression unary && IsOrdinaryUnaryNegate(unary))
            {
                if (count + 1 > CoefficientWalkNodes + 2) return false;
                stack[count++] = unary.Operand;
            }
        }

        return true;
    }

    /// <summary>Whether <paramref name="expression"/> is an ordinary <c>Multiply</c> node, by type tests first.</summary>
    /// <param name="expression">A coefficient.</param>
    /// <returns><see langword="true"/> for an ordinary product.</returns>
    private static bool IsOrdinaryProduct(Expression expression)
        => expression is BinaryExpression { NodeType: ExpressionType.Multiply } product && IsOrdinaryBinaryArithmetic(product);
}
