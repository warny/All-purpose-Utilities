using System.Collections.Generic;
using System.Linq.Expressions;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// Mission FLATTEN-MULT, Q-R1 (see <c>docs/expressions/SimplifierFlatten.md</c> §36): the canonical product merges the factors
/// of one base, as <see cref="ExpressionSimplifier.MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)"/>
/// merges them on the binary products of the next call.
/// </summary>
public partial class ExpressionSimplifier
{
    /// <summary>
    /// The largest number of inert factors whose bases <see cref="MergeEqualBaseFactors"/> compares; a longer product keeps
    /// the historical canonicalization (its merges are left to the binary rule of a later call).
    /// </summary>
    internal const int EqualBaseMergeMaxFactors = 32;

    /// <summary>
    /// Gets or sets whether the canonical product leaves the factors of one base unmerged (the engine of <c>master</c>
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
    /// Merges the inert factors of a canonical product that share a base into one power, in collection order:
    /// <c>x * (x ** 2)</c> gives <c>x ** 3</c>, <c>(y * x) * (x ** 2)</c> gives <c>y * (x ** 3)</c>.
    /// </summary>
    /// <param name="factors">The inert factors, after <see cref="NormalizeProductFactors"/>; updated in place, never emptied.</param>
    /// <returns><see langword="true"/> when at least one pair was merged (the factors must then be normalized again).</returns>
    /// <remarks>
    /// <para>
    /// <b>Why (Q-R1).</b> The multiplication rules are binary: <see cref="MultiplicationOfEqualsElements(BinaryExpression,
    /// Expression, Expression)"/> merges two operands of one base, and the canonicalization of a product only collected, sorted
    /// and rebuilt its factors. A product built by a rule from factors of different operands (<c>(y * x) / (3 / (x ** 2))</c>
    /// gives <c>(y * x) * (x ** 2)</c> through <see cref="DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)"/>)
    /// was therefore rebuilt as <c>y * (x * (x ** 2))</c>, and only the next call met <c>x * (x ** 2)</c> as a binary node. The
    /// canonicalization is the one place every product goes through, flattened: the merge is made there once, on the whole
    /// list of factors, instead of being left to the binary levels of another call.
    /// </para>
    /// <para>
    /// <b>The same rewrite as the rule.</b> A factor is <c>b ** e</c> for an ordinary power and <c>b ** 1</c> otherwise; two factors
    /// merge when <see cref="ExpressionComparer.RuleCandidatesEqual"/> finds their bases equal and the base is a
    /// <see cref="double"/> (the only type <see cref="Expression.Power(Expression, Expression)"/> supports), into
    /// <c>TransformCore(b ** TransformCore(e1 + e2))</c>, exactly what the rule builds. No new identity is used: the rule already
    /// took that latitude on the same two factors, and the product of the other factors is unchanged (the canonical order already
    /// reassociates them). The pairs are compared in collection order, each factor against the first factor of every base
    /// met before it, so the merges are deterministic; a merged factor keeps the position of the first one.
    /// </para>
    /// <para>
    /// <b>Conditions.</b> The built-in type only (<see cref="StabilizesRebuiltForms"/>): a derived simplifier keeps its products.
    /// Only the inert factors are given (the pinned ones were split off). The merge declines when user code is reachable in the
    /// operation (<see cref="ExpressionResourceBudget.UserCodeReachable"/>), so the comparisons that may run a user
    /// <see cref="object.Equals(object?)"/> keep their historical number and order (DUAL review), and above
    /// <see cref="EqualBaseMergeMaxFactors"/> factors (the comparisons are at most quadratic in the factor count). A pair is
    /// compared only when the canonical keys of the two bases are equal, a cheap necessary condition for two prepared
    /// bases to be structurally equal; the comparisons and keys consume the budgets of the operation.
    /// </para>
    /// </remarks>
    private bool MergeEqualBaseFactors(List<Expression> factors)
    {
        if (t_equalBaseFactorMergeDisabled || factors.Count < 2 || factors.Count > EqualBaseMergeMaxFactors) return false;

        int candidates = 0;
        foreach (Expression factor in factors)
        {
            if (factor.Type == typeof(double)) candidates++;
        }

        if (candidates < 2) return false;

        ParameterExpression[][] scopes = CaptureLexicalScopeSnapshot();
        var bases = new List<(int Index, Expression Base, ExpressionCanonicalOrder.KeyNode Key, List<Expression> Exponents)>();
        var absorbed = new HashSet<int>();
        bool merged = false;
        bool guardRead = false;
        for (int index = 0; index < factors.Count; index++)
        {
            Expression factor = factors[index];
            if (factor.Type != typeof(double)) continue;
            (Expression factorBase, Expression exponent) = SplitPower(factor);
            ExpressionCanonicalOrder.KeyNode key = GetCanonicalKey(factorBase, scopes, record: false);

            bool found = false;
            foreach ((int _, Expression groupBase, ExpressionCanonicalOrder.KeyNode groupKey, List<Expression> exponents) in bases)
            {
                if (key.CompareTo(groupKey) != 0) continue;

                // Two parameters are the same base when they are the same object (the comparer's own fast path): no comparison.
                bool parameters = groupBase is ParameterExpression && factorBase is ParameterExpression;
                if (parameters && !ReferenceEquals(groupBase, factorBase)) continue;

                // The guard is read at the first candidate pair only: a product without one walks nothing. A merge in an operation
                // that may run user code is left to the binary rule of a later call, whose comparisons the historical engine made.
                if (!guardRead)
                {
                    if (ExpressionResourceBudget.UserCodeReachable) return false;
                    guardRead = true;
                }

                if (!parameters && !ExpressionComparer.RuleCandidatesEqual(groupBase, factorBase)) continue;

                exponents.Add(exponent);
                absorbed.Add(index);
                found = true;
                merged = true;
                break;
            }

            if (!found) bases.Add((index, factorBase, key, [exponent]));
        }

        if (!merged) return false;

        // The merged factor of each base takes the place of its first factor; the others go.
        var result = new List<Expression>(factors.Count);
        var mergedAt = new Dictionary<int, Expression>();
        foreach ((int first, Expression groupBase, ExpressionCanonicalOrder.KeyNode _, List<Expression> exponents) in bases)
        {
            if (exponents.Count < 2) continue;

            // The rule's own construction, pair by pair in collection order: b ** (e1 + e2), then (b ** s) * b ** e3...
            Expression sum = exponents[0];
            for (int i = 1; i < exponents.Count; i++) sum = TransformCore(Expression.Add(sum, exponents[i]));
            mergedAt[first] = TransformCore(Expression.Power(groupBase, sum));
        }

        for (int index = 0; index < factors.Count; index++)
        {
            if (mergedAt.TryGetValue(index, out Expression? power))
            {
                CollectMultiplicativeFactors(result, power);
                continue;
            }

            if (absorbed.Contains(index)) continue;
            result.Add(factors[index]);
        }

        factors.Clear();
        factors.AddRange(result);
        return true;
    }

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
