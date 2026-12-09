using System.Collections.Generic;
using System.Linq.Expressions;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// Mission FLATTEN-MULT, Q-R1 (see <c>docs/expressions/SimplifierFlatten.md</c> §36): the canonical product makes, in the same call,
/// the merges of factors of one base that
/// <see cref="ExpressionSimplifier.MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)"/> made on the binary
/// products of the next call.
/// </summary>
public partial class ExpressionSimplifier
{
    /// <summary>
    /// The largest number of factors whose tail <see cref="MergeEqualBaseTail"/> merges; a longer product keeps the historical
    /// canonicalization (its merges are left to the binary rule of a later call).
    /// </summary>
    internal const int EqualBaseMergeMaxFactors = 32;

    /// <summary>
    /// Gets or sets whether the canonical product leaves the merges of its tail to the next call (the engine of <c>master</c>
    /// <c>49202e0a</c>) on the current thread. Internal switch of the audit harness and of the tests; <see langword="false"/>
    /// (the merge active) by default.
    /// </summary>
    internal static bool EqualBaseFactorMergeDisabled
    {
        get => t_equalBaseFactorMergeDisabled;
        set => t_equalBaseFactorMergeDisabled = value;
    }

    /// <summary>Backing field of <see cref="EqualBaseFactorMergeDisabled"/>.</summary>
    [System.ThreadStatic]
    private static bool t_equalBaseFactorMergeDisabled;

    /// <summary>
    /// Merges the factors of one base at the end of a sorted canonical product, as the next call merges them: <c>x * (x ** 2)</c>
    /// gives <c>x ** 3</c>, <c>y * (x * (x ** 2))</c> gives <c>y * (x ** 3)</c>.
    /// </summary>
    /// <param name="ordered">The inert factors in canonical order (no pinned factor); updated in place, never emptied.</param>
    /// <returns><see langword="true"/> when the tail was merged (the factors must then be normalized and sorted again).</returns>
    /// <remarks>
    /// <para>
    /// <b>Why (Q-R1).</b> The multiplication rules are binary, and the canonicalization of a product only collected, sorted and
    /// rebuilt its factors. A product built by a rule from factors of different operands (<c>(y * x) / (3 / (x ** 2))</c> gives
    /// <c>(y * x) * (x ** 2)</c> through <see cref="DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)"/>) was
    /// rebuilt as <c>y * (x * (x ** 2))</c>, and only the next call met <c>x * (x ** 2)</c> as a binary node and merged it.
    /// </para>
    /// <para>
    /// <b>Exactly the next call.</b> The canonical product is right-associated: the next call transforms its innermost node
    /// first, the product of the two last factors, where
    /// <see cref="MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)"/> merges two factors of one base into
    /// <c>TransformCore(b ** TransformCore(e1 + e2))</c> (a factor is <c>b ** e</c> for an ordinary power, <c>b ** 1</c>
    /// otherwise, and the base a <see cref="double"/>). After a merge, the enclosing node is the previous factor times the
    /// merged one, two operands again; after a node that merges nothing, the enclosing node is a factor times a product, which
    /// the rule never merges. So this method merges the last factor with the previous one while their bases are equal and
    /// stops at the first one that differs, which is the next call's work; its caller then normalizes, sorts and merges the new
    /// tail again, which is the work of the calls after it, until nothing merges. A product is therefore rebuilt into the fixed
    /// point the historical engine reached after several calls, and never merged further: two factors of one base that are not
    /// at the tail (<c>x * (y * x)</c>) stay apart, as they always did. The merge is the rule's own construction, so no identity
    /// is added and the power rules keep their domain.
    /// </para>
    /// <para>
    /// <b>Conditions.</b> The built-in type only (<see cref="StabilizesRebuiltForms"/>), and a product without pinned factors: a
    /// pinned factor is placed last, so the next call's innermost node holds it and the rule's effect gate refused it. At most
    /// <see cref="EqualBaseMergeMaxFactors"/> factors. Two parameters are the same base when they are the same object (the
    /// comparer's fast path); other bases are compared with <see cref="ExpressionComparer.RuleCandidatesEqual"/>, as the rule
    /// compares them, once their canonical keys are equal (a necessary condition for two prepared bases, so a product without a
    /// candidate pair reads neither the guard nor the comparer; a pair the keys separate is left to the next call, as before). The merge declines when user code is reachable in the operation
    /// (<see cref="ExpressionResourceBudget.UserCodeReachable"/>, read at the first candidate pair only), so an operation that may
    /// run a user <see cref="object.Equals(object?)"/> keeps the historical comparisons (mission DUAL, decision kept by the owner). A
    /// merged power that folds to a non-finite constant is kept, as the next call kept it: its caller folds the constants again and
    /// absorbs a <c>NaN</c> under the policy, as the canonicalization of the next call did (review of #739, R4).
    /// </para>
    /// </remarks>
    /// <param name="scopes">The lexical scope snapshot of the canonicalization, for the canonical keys of the bases.</param>
    private bool MergeEqualBaseTail(List<Expression> ordered, ParameterExpression[][] scopes)
    {
        if (t_equalBaseFactorMergeDisabled || ordered.Count < 2 || ordered.Count > EqualBaseMergeMaxFactors) return false;
        Expression merged = ordered[^1];
        int first = ordered.Count - 1;
        bool guardRead = false;
        while (first > 0 && merged.Type == typeof(double))
        {
            Expression previous = ordered[first - 1];
            if (previous.Type != typeof(double)) break;
            Expression previousBase = BaseOf(previous);
            Expression mergedBase = BaseOf(merged);

            // Two bases of different node types are never the same structure: no key, no allocation (most products end here).
            if (previousBase.NodeType != mergedBase.NodeType) break;
            bool parameters = previousBase is ParameterExpression && mergedBase is ParameterExpression;
            if (parameters && !ReferenceEquals(previousBase, mergedBase)) break;

            // Equal canonical keys are necessary for two prepared bases to be the same structure: a cheap filter, so that a
            // product without a candidate pair reads neither the guard nor the comparer.
            if (!parameters && GetCanonicalKey(previousBase, scopes, record: false).CompareTo(GetCanonicalKey(mergedBase, scopes, record: false)) != 0) break;
            if (!guardRead)
            {
                if (ExpressionResourceBudget.UserCodeReachable) return false;
                guardRead = true;
            }

            if (!parameters && !MultiplicationBasesEqual(previousBase, mergedBase)) break;

            // The rule on the node previous * merged (its left and right operands): TransformCore(b ** TransformCore(e1 + e2)).
            Expression power = BuildMergedPower(previousBase, SplitPower(previous).Exponent, SplitPower(merged).Exponent);
            merged = power;
            first--;
        }

        if (first == ordered.Count - 1) return false;

        ordered.RemoveRange(first, ordered.Count - first);
        CollectMultiplicativeFactors(ordered, merged);
        return true;
    }

    /// <summary>
    /// Compares two bases of factors as <see cref="MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)"/>
    /// compares them: <see cref="ExpressionComparer.RuleCandidatesEqual"/>, attributed to
    /// <see cref="ExpressionComparer.ComparisonOrigin.Multiplication"/> while a diagnostic capture is active. Shared by the rule and
    /// the tail merge of the canonical product (review of #739, R3 and R5).
    /// </summary>
    /// <param name="left">The base of the left factor.</param>
    /// <param name="right">The base of the right factor.</param>
    /// <returns><see langword="true"/> when the bases are equal for the rule.</returns>
    private static bool MultiplicationBasesEqual(Expression left, Expression right)
    {
        if (!ExpressionComparer.IsDiagnosticCaptureActive) return ExpressionComparer.RuleCandidatesEqual(left, right);

        ExpressionComparer.ComparisonOrigin previousOrigin = ExpressionComparer.CurrentComparisonOrigin;
        ExpressionComparer.CurrentComparisonOrigin = ExpressionComparer.ComparisonOrigin.Multiplication;
        try
        {
            return ExpressionComparer.RuleCandidatesEqual(left, right);
        }
        finally
        {
            ExpressionComparer.CurrentComparisonOrigin = previousOrigin;
        }
    }

    /// <summary>
    /// The merged power of two factors of one base, as <see cref="MultiplicationOfEqualsElements(BinaryExpression, Expression,
    /// Expression)"/> builds it: <c>TransformCore(b ** TransformCore(e1 + e2))</c>. Shared by the rule and the tail merge (review of
    /// #739, R3); each caller keeps its own admission (the rule: ordinary product, a <see cref="double"/> base; the tail merge: the
    /// conditions of <see cref="MergeEqualBaseTail"/>).
    /// </summary>
    /// <param name="factorBase">The common base (a <see cref="double"/>).</param>
    /// <param name="leftExponent">The exponent of the left factor.</param>
    /// <param name="rightExponent">The exponent of the right factor.</param>
    /// <returns>The transformed power.</returns>
    private Expression BuildMergedPower(Expression factorBase, Expression leftExponent, Expression rightExponent)
        => TransformCore(Expression.Power(factorBase, TransformCore(Expression.Add(leftExponent, rightExponent))));
    /// <summary>The base <see cref="SplitPower"/> returns, without building the implicit exponent.</summary>
    /// <param name="factor">The factor.</param>
    /// <returns>The left operand of an ordinary power, otherwise the factor.</returns>
    private Expression BaseOf(Expression factor)
        => factor is BinaryExpression { NodeType: ExpressionType.Power } power && IsOrdinaryBinaryArithmetic(power) ? power.Left : factor;
    /// <summary>
    /// Splits a factor into the base and the exponent <see cref="MultiplicationOfEqualsElements(BinaryExpression, Expression,
    /// Expression)"/> reads: the operands of an ordinary power, otherwise the factor and the constant <c>1</c>.
    /// </summary>
    /// <param name="factor">The factor.</param>
    /// <returns>The base and the exponent.</returns>
    private (Expression Base, Expression Exponent) SplitPower(Expression factor)
        => factor is BinaryExpression { NodeType: ExpressionType.Power } power && IsOrdinaryBinaryArithmetic(power)
            ? (power.Left, power.Right)
            : (factor, Expression.Constant(System.Convert.ChangeType(1, factor.Type)));
}
