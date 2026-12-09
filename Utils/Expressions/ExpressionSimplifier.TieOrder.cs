using System.Collections.Generic;
using System.Linq.Expressions;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// Mission FLATTEN-MULT, L-3 (see <c>docs/expressions/SimplifierFlatten.md</c> §36): the collection order of the difference that
/// <see cref="ExpressionSimplifier.AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)"/> builds.
/// </summary>
public partial class ExpressionSimplifier
{
    /// <summary>
    /// The mark of the difference whose finalization collects the subtrahend first, set by
    /// <see cref="TransformKeepingLeadingSubtrahend"/> or <see cref="TransformCoreKeepingLeadingSubtrahend"/> while they transform
    /// that difference, and consumed by the first finalization of a subtraction of exactly its two prepared operands.
    /// </summary>
    [System.ThreadStatic]
    private static LeadingSubtrahend? t_leadingSubtrahend;

    /// <summary>
    /// Gets or sets whether the source order of a rewritten <c>(-a) + s</c> is given up (the engine of <c>master</c>
    /// <c>49202e0a</c>) on the current thread. Internal switch of the audit harness and of the tests, which compare the engine
    /// with and without the correction; <see langword="false"/> (the correction active) by default.
    /// </summary>
    internal static bool LeadingSubtrahendOrderDisabled
    {
        get => t_leadingSubtrahendOrderDisabled;
        set => t_leadingSubtrahendOrderDisabled = value;
    }

    /// <summary>Backing field of <see cref="LeadingSubtrahendOrderDisabled"/>.</summary>
    [System.ThreadStatic]
    private static bool t_leadingSubtrahendOrderDisabled;

    /// <summary>
    /// The operands of a marked difference <c>s - a</c>. This type only holds data (and records the prepared operands the
    /// transformation of the difference builds).
    /// </summary>
    private sealed class LeadingSubtrahend
    {
        /// <summary>Creates a mark whose prepared operands are known.</summary>
        /// <param name="minuend">The prepared <c>s</c>.</param>
        /// <param name="subtrahend">The prepared <c>a</c>.</param>
        public LeadingSubtrahend(Expression minuend, Expression subtrahend)
        {
            Minuend = minuend;
            Subtrahend = subtrahend;
        }

        /// <summary>Creates a mark whose operands the transformation still has to prepare.</summary>
        /// <param name="difference">The raw difference.</param>
        public LeadingSubtrahend(BinaryExpression difference)
        {
            RawMinuend = difference.Left;
            RawSubtrahend = difference.Right;
        }

        /// <summary>
        /// Gets whether the mark comes from the re-preparing path, whose operands are not proven inert arithmetic: its order is
        /// applied only when no user code is reachable in the operation.
        /// </summary>
        public bool RequiresUserCodeGuard => RawMinuend is not null;

        /// <summary>The raw <c>s</c>, whose preparation is recorded; <see langword="null"/> when the prepared one is given.</summary>
        public Expression? RawMinuend { get; }

        /// <summary>The raw <c>a</c>, whose preparation is recorded; <see langword="null"/> when the prepared one is given.</summary>
        public Expression? RawSubtrahend { get; }

        /// <summary>The prepared <c>s</c>, once known.</summary>
        public Expression? Minuend { get; private set; }

        /// <summary>The prepared <c>a</c>, once known.</summary>
        public Expression? Subtrahend { get; private set; }

        /// <summary>
        /// Records the preparation of a raw operand of the difference. The operands of the difference are prepared last, after
        /// any occurrence of the same objects inside <c>s</c> (a shared node), so the last record is the operand's own.
        /// </summary>
        /// <param name="raw">The expression <see cref="PrepareExpression"/> received.</param>
        /// <param name="prepared">What it returns.</param>
        public void Capture(Expression raw, Expression prepared)
        {
            if (ReferenceEquals(raw, RawMinuend)) Minuend = prepared;
            else if (ReferenceEquals(raw, RawSubtrahend)) Subtrahend = prepared;
        }
    }

    /// <summary>
    /// Transforms the difference <c>s - a</c> that <see cref="AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)"/>
    /// builds for <c>(-a) + s</c> from prepared operands, so that its finalization, when no rule rewrites it, collects <c>a</c>
    /// before the terms of <c>s</c>: the position <c>a</c> has in the source.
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
    /// the chain (a quotient, a power, a call, a product of a sum in <c>R</c>): <c>0 - a</c> becomes <c>-a</c>, and
    /// <c>(-a) + R</c> becomes <c>R - a</c>, whose canonicalization collected the terms of <c>R</c> first. Two leading subtracted
    /// terms whose keys tie were therefore swapped at every call: <c>(0 - x) + ((0 - y) + (z / w))</c> and
    /// <c>(0 - y) + ((0 - x) + (z / w))</c> alternated (a free cycle of period 2). Collecting <c>a</c> first gives the order the
    /// canonical form is written in, so collecting the result again rebuilds it: the form is a fixed point.
    /// </para>
    /// <para>
    /// <b>What it changes.</b> Only the order of the collected terms, before the same canonicalization: the same terms, signs,
    /// merges and groupings, the same evaluations (no operand is prepared, compared or evaluated in addition, the subtraction rules
    /// run as before), and a different form only when two terms tie (the stable sort is otherwise the same). This path is reached
    /// with prepared operands only, that is for the exact built-in type, outside any lambda and on inert arithmetic
    /// (<see cref="EqualsKeepingSimplifiedForms"/>).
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
    /// <see cref="TransformKeepingLeadingSubtrahend"/> for the path that prepares the operands of the difference again
    /// (<see cref="ExpressionTransformer.TransformCore(Expression)"/>): a call, a member access, an opaque constant, a lambda scope.
    /// </summary>
    /// <param name="difference">The difference <c>s - a</c>, built from the raw operands.</param>
    /// <returns>The result of <see cref="ExpressionTransformer.TransformCore(Expression)"/> on the difference.</returns>
    /// <remarks>
    /// <para>
    /// The transformation prepares <c>s</c>, then <c>a</c>, through <see cref="PrepareExpression"/>, which records their
    /// prepared forms in the mark; the finalization then recognizes the two objects as above. Nothing else is prepared,
    /// compared or evaluated.
    /// </para>
    /// <para>
    /// <b>Conditions.</b> The built-in type only (<see cref="StabilizesRebuiltForms"/>: a derived simplifier keeps its own order, the
    /// level by level references of the tests follow the built-in type), and only when no user code is reachable in the operation
    /// (<see cref="ExpressionResourceBudget.UserCodeReachable"/>, read only when the marked difference is finalized): the collection order
    /// decides the order in which the canonicalization keys, groups and compares the terms, so an operation that may run a
    /// user <see cref="object.Equals(object?)"/> keeps the historical order of those calls (mission DUAL, review decision kept by
    /// the owner). A chain Flatten admits is canonicalized by its rule, not by the finalization: the mark is then left unused and
    /// released, the historical order kept.
    /// </para>
    /// </remarks>
    private Expression TransformCoreKeepingLeadingSubtrahend(BinaryExpression difference)
    {
        if (t_leadingSubtrahendOrderDisabled || !StabilizesRebuiltForms) return TransformCore(difference);

        LeadingSubtrahend? previous = t_leadingSubtrahend;
        t_leadingSubtrahend = new LeadingSubtrahend(difference);
        try
        {
            return TransformCore(difference);
        }
        finally
        {
            t_leadingSubtrahend = previous;
        }
    }

    /// <summary>
    /// Tells whether the finalization of a subtraction of <paramref name="left"/> and <paramref name="right"/> is the marked
    /// difference, and consumes the mark when it is.
    /// </summary>
    /// <param name="nodeType">The node type of the finalized additive node.</param>
    /// <param name="left">Its prepared left operand.</param>
    /// <param name="right">Its prepared right operand.</param>
    /// <returns><see langword="true"/> when the subtrahend is collected first.</returns>
    private static bool ConsumeLeadingSubtrahend(ExpressionType nodeType, Expression left, Expression right)
    {
        if (nodeType != ExpressionType.Subtract || t_leadingSubtrahend is not { } mark) return false;
        if (mark.Minuend is null || !ReferenceEquals(mark.Minuend, left) || !ReferenceEquals(mark.Subtrahend, right)) return false;
        t_leadingSubtrahend = null;

        // The guard is read only here, when the order would change: a mark of the re-preparing path may hold user code.
        return !mark.RequiresUserCodeGuard || !ExpressionResourceBudget.UserCodeReachable;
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
