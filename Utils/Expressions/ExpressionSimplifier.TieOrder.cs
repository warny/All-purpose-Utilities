using System.Collections.Generic;
using System.Linq.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// Mission FLATTEN-MULT, L-3 (see <c>docs/expressions/SimplifierFlatten.md</c> §36): the collection order of the difference that
/// <see cref="ExpressionSimplifier.AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)"/> builds.
/// </summary>
public partial class ExpressionSimplifier
{
    /// <summary>
    /// The prepared operands of the difference whose finalization collects the subtrahend first, set by
    /// <see cref="TransformKeepingLeadingSubtrahend"/> while it transforms that difference and consumed by the first
    /// finalization of a subtraction of exactly these two objects.
    /// </summary>
    [System.ThreadStatic]
    private static LeadingSubtrahend? t_leadingSubtrahend;

    /// <summary>
    /// Gets or sets whether the source order of a rewritten <c>(-a) + s</c> is kept (mission FLATTEN-MULT, L-3) on the current
    /// thread. Internal switch of the audit harness and of the tests, which compare the engine with and without the correction;
    /// <see langword="false"/> (the correction active) by default.
    /// </summary>
    internal static bool LeadingSubtrahendOrderDisabled
    {
        get => t_leadingSubtrahendOrderDisabled;
        set => t_leadingSubtrahendOrderDisabled = value;
    }

    /// <summary>Backing field of <see cref="LeadingSubtrahendOrderDisabled"/>.</summary>
    [System.ThreadStatic]
    private static bool t_leadingSubtrahendOrderDisabled;

    /// <summary>The two prepared operands of a marked difference. This type only holds data.</summary>
    /// <param name="Minuend">The prepared left operand (the rest of the sum, <c>s</c>).</param>
    /// <param name="Subtrahend">The prepared right operand (the operand of the negation, <c>a</c>).</param>
    private sealed record LeadingSubtrahend(Expression Minuend, Expression Subtrahend);

    /// <summary>
    /// Transforms the difference <c>s - a</c> that <see cref="AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)"/>
    /// builds for <c>(-a) + s</c>, so that its finalization, when no rule rewrites it, collects <c>a</c> before the terms of
    /// <c>s</c>: the position <c>a</c> has in the source.
    /// </summary>
    /// <param name="difference">The difference <c>s - a</c>, built from the raw operands.</param>
    /// <param name="minuend">The prepared form of <c>s</c>.</param>
    /// <param name="subtrahend">The prepared form of <c>a</c>.</param>
    /// <returns>The result of <see cref="ExpressionTransformer.TransformCoreWithPreparedOperands"/> on the difference.</returns>
    /// <remarks>
    /// <para>
    /// <b>The cycle (L-3).</b> The additive canonicalization orders its terms by a stable sort of their canonical keys, so the
    /// terms whose keys tie (free parameters of one type: their key is their type alone, never their name) keep their collection
    /// order. The canonical form of a sum written <c>(0 - a) + R</c> is simplified again level by level whenever Flatten refuses
    /// the chain (a quotient, a power, a product of a sum in <c>R</c>): <c>0 - a</c> becomes <c>-a</c>, and
    /// <c>(-a) + R</c> becomes <c>R - a</c>, whose canonicalization collected the terms of <c>R</c> first. Two leading subtracted
    /// terms whose keys tie were therefore swapped at every call: <c>(0 - x) + ((0 - y) + (z / w))</c> and
    /// <c>(0 - y) + ((0 - x) + (z / w))</c> alternated (a free cycle of period 2). Collecting <c>a</c> first gives the order the
    /// canonical form is written in, so collecting the result again rebuilds it: the form is a fixed point.
    /// </para>
    /// <para>
    /// <b>What it changes.</b> Only the order of the collected terms, before the same canonicalization: the same terms, signs,
    /// merges and groupings, the same evaluations (no operand is prepared, compared or evaluated in addition, the subtraction rules
    /// run as before), and a different form only when two terms tie (the stable sort is otherwise the same). The rule reaches this
    /// path only with prepared operands, that is for the exact built-in type, outside any lambda and on inert arithmetic
    /// (<see cref="EqualsKeepingSimplifiedForms"/>), so a derived simplifier and user code keep the historical order.
    /// </para>
    /// <para>
    /// <b>Scope of the mark.</b> The mark is the pair of prepared operand objects: only the finalization of a subtraction of these
    /// two very objects reads it, and it consumes it. A nested treatment that rebuilds the difference with the same two objects
    /// is the same difference, for which the source order is the right one too; the previous mark is restored in
    /// <see langword="finally"/>, so nested rewrites never see the mark of an enclosing one.
    /// </para>
    /// </remarks>
    private Expression TransformKeepingLeadingSubtrahend(BinaryExpression difference, Expression minuend, Expression subtrahend)
    {
        if (t_leadingSubtrahendOrderDisabled) return TransformCoreWithPreparedOperands(difference, minuend, subtrahend);

        LeadingSubtrahend? previous = t_leadingSubtrahend;
        t_leadingSubtrahend = new LeadingSubtrahend(minuend, subtrahend);
        try
        {
            return TransformCoreWithPreparedOperands(difference, minuend, subtrahend);
        }
        finally
        {
            t_leadingSubtrahend = previous;
        }
    }

    /// <summary>
    /// Tells whether the finalization of a subtraction of <paramref name="left"/> and <paramref name="right"/> is the marked
    /// difference of <see cref="TransformKeepingLeadingSubtrahend"/>, and consumes the mark when it is.
    /// </summary>
    /// <param name="nodeType">The node type of the finalized additive node.</param>
    /// <param name="left">Its prepared left operand.</param>
    /// <param name="right">Its prepared right operand.</param>
    /// <returns><see langword="true"/> when the subtrahend is collected first.</returns>
    private static bool ConsumeLeadingSubtrahend(ExpressionType nodeType, Expression left, Expression right)
    {
        if (nodeType != ExpressionType.Subtract || t_leadingSubtrahend is not { } mark) return false;
        if (!ReferenceEquals(mark.Minuend, left) || !ReferenceEquals(mark.Subtrahend, right)) return false;
        t_leadingSubtrahend = null;
        return true;
    }

    /// <summary>
    /// <see cref="CanonicalizeAdditiveExpression"/> of <c>left - right</c> with <paramref name="right"/> collected first (see
    /// <see cref="TransformKeepingLeadingSubtrahend"/>).
    /// </summary>
    /// <param name="left">The prepared minuend.</param>
    /// <param name="right">The prepared subtrahend.</param>
    /// <param name="type">The result type of the ordinary additive node.</param>
    /// <returns>The canonical additive form.</returns>
    private Expression CanonicalizeAdditiveExpressionSubtrahendFirst(Expression left, Expression right, System.Type type)
    {
        var terms = new List<(Expression Term, bool IsNegative)>();
        CollectAdditiveTerms(terms, right, true);
        CollectAdditiveTerms(terms, left, false);
        return CanonicalizeAdditiveTerms(terms, type);
    }
}
