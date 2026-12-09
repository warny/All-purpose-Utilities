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
    /// The prepared node of the difference whose finalization collects the subtrahend first, set by
    /// <see cref="TransformKeepingLeadingSubtrahend"/> or <see cref="TransformCoreKeepingLeadingSubtrahend"/> while they transform
    /// that difference, and consumed by the finalization of that very node.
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
    /// The mark of a difference <c>s - a</c>: the prepared node its transformation finalizes, known at once (prepared operands) or
    /// recorded by the probe of the transformer when the transformation prepares it. This type only holds data.
    /// </summary>
    private sealed class LeadingSubtrahend
    {
        /// <summary>Creates a mark of a node rebuilt by the caller.</summary>
        /// <param name="node">The prepared node.</param>
        public LeadingSubtrahend(BinaryExpression node) => Node = node;

        /// <summary>Creates a mark whose node the transformation records through <paramref name="probe"/>.</summary>
        /// <param name="probe">The probe of the raw difference.</param>
        public LeadingSubtrahend(PreparedBinaryProbe probe) => Probe = probe;

        /// <summary>The node rebuilt by the caller, or <see langword="null"/> for a probed mark.</summary>
        private BinaryExpression? Node { get; }

        /// <summary>The probe of the raw difference, or <see langword="null"/> for a rebuilt node.</summary>
        private PreparedBinaryProbe? Probe { get; }

        /// <summary>Gets the prepared node of the difference, once known.</summary>
        public BinaryExpression? Prepared => Node ?? Probe?.Prepared;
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
    /// run as before), and a different form only when two terms tie (the stable sort is otherwise the same).
    /// </para>
    /// <para>
    /// <b>Identity of the mark (review of #739, R1).</b> The node is rebuilt here (<see cref="ExpressionTransformer.CopyBinaryExpression"/>,
    /// as <see cref="ExpressionTransformer.TransformCoreWithPreparedOperands"/> rebuilds it) and given to the transformation with
    /// <see cref="ExpressionTransformer.TransformCoreWithPreparedNode"/>: the mark is that object, which only this transformation
    /// receives, so only its own finalization can consume it; a rule that rewrites the difference finalizes other nodes, which keep
    /// the historical order. The previous mark is restored in <see langword="finally"/>, so nested rewrites, refusals and exceptions
    /// leave nothing behind.
    /// </para>
    /// <para>
    /// <b>Conditions.</b> This path is reached with prepared operands only, that is for the exact built-in type, outside any lambda
    /// and on inert arithmetic (<see cref="EqualsKeepingSimplifiedForms"/>). Like the re-preparing path, the order is applied only
    /// when no user code is reachable in the operation (review of #739, R2): the collection order decides the order in which the
    /// canonicalization of the enclosing sum keys, groups and compares the terms, so an operation that may run user code keeps the
    /// historical sequence of those calls (mission DUAL, decision of PR #732).
    /// </para>
    /// </remarks>
    private Expression TransformKeepingLeadingSubtrahend(BinaryExpression difference, Expression minuend, Expression subtrahend)
    {
        if (t_leadingSubtrahendOrderDisabled) return TransformCoreWithPreparedOperands(difference, minuend, subtrahend);

        ExpressionResourceBudget.EnsureStack();
        BinaryExpression node = CopyBinaryExpression(difference, minuend, subtrahend);
        LeadingSubtrahend? previous = t_leadingSubtrahend;
        t_leadingSubtrahend = new LeadingSubtrahend(node);
        try
        {
            return TransformCoreWithPreparedNode(difference, node);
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
    /// The raw difference is a fresh object, watched by the probe of the transformer
    /// (<see cref="ExpressionTransformer.WatchPreparedBinary"/>): the preparation of that object records the node it builds, which
    /// is the node the finalization receives. Nothing else is prepared, compared or evaluated. A chain Flatten admits is
    /// canonicalized by its rule, without preparing the difference as a node: the mark is then unused and released, the historical
    /// order kept.
    /// </para>
    /// <para>
    /// <b>Conditions.</b> The built-in type only (<see cref="StabilizesRebuiltForms"/>: a derived simplifier keeps its own order, the
    /// level by level references of the tests follow the built-in type), and only when no user code is reachable in the operation
    /// (<see cref="ExpressionResourceBudget.UserCodeReachable"/>, read only when the marked difference is finalized).
    /// </para>
    /// </remarks>
    private Expression TransformCoreKeepingLeadingSubtrahend(BinaryExpression difference)
    {
        if (t_leadingSubtrahendOrderDisabled || !StabilizesRebuiltForms) return TransformCore(difference);

        PreparedBinaryProbe probe = WatchPreparedBinary(difference, out PreparedBinaryProbe? previousProbe);
        LeadingSubtrahend? previous = t_leadingSubtrahend;
        t_leadingSubtrahend = new LeadingSubtrahend(probe);
        try
        {
            return TransformCore(difference);
        }
        finally
        {
            t_leadingSubtrahend = previous;
            RestorePreparedBinaryProbe(previousProbe);
        }
    }

    /// <summary>
    /// Tells whether <paramref name="node"/> is the prepared node of the marked difference, and consumes the mark when it is.
    /// </summary>
    /// <param name="node">The finalized additive node.</param>
    /// <returns><see langword="true"/> when the subtrahend is collected first.</returns>
    private static bool ConsumeLeadingSubtrahend(BinaryExpression node)
    {
        if (node.NodeType != ExpressionType.Subtract || t_leadingSubtrahend is not { } mark) return false;
        if (!ReferenceEquals(mark.Prepared, node)) return false;
        t_leadingSubtrahend = null;

        // The guard is read only here, when the order would change (both paths, review of #739, R2).
        return !ExpressionResourceBudget.UserCodeReachable;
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
