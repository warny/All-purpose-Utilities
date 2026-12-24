using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// The flatten rule of <see cref="ExpressionSimplifier"/> (see <c>docs/expressions/SimplifierFlatten.md</c>): a sum or
/// difference of distinct linear terms is canonicalized once, from the terms of the whole chain, instead of once per level.
/// </summary>
public partial class ExpressionSimplifier
{
    /// <summary>
    /// Canonicalizes a whole <em>linear chain</em> at once: each term is prepared once, in source order, and the prepared
    /// terms are given to the code that canonicalizes the root of the chain level by level.
    /// </summary>
    /// <param name="source">The raw root of the chain: an ordinary <c>Add</c> or <c>Subtract</c> node.</param>
    /// <param name="terms">The raw signed terms of the chain, in source order.</param>
    /// <param name="dispatcher">
    /// The dispatcher of the additive group, which runs the additive signature rules on a level of an anchored chain's fallback.
    /// </param>
    /// <returns>The canonical additive form of the chain; never <see langword="null"/>.</returns>
    /// <remarks>
    /// <para>
    /// <b>Admission.</b> The rule only receives the chains <see cref="FlattenAdmission"/> admitted, the linear chains
    /// (<see cref="IsLinearChain"/>): the engine asks the admission of every chain root before it extracts anything, at the
    /// single place that invokes a flatten rule. The rule therefore never declines, and nothing is prepared before the
    /// decision. Every other chain is simplified level by level, exactly as before the rule existed.
    /// </para>
    /// <para>
    /// <b>Why a restricted family.</b> Level by level, the result of a chain is not the canonicalization of its terms in
    /// general: the rules of every inner node see the canonical form of its two operands, so the result depends on the
    /// grouping of the source (<c>a + a</c> is <c>2 * a</c> but <c>a + (b + a)</c> is <c>(a + a) + b</c>;
    /// <c>2 * a + 2 * b</c> is <c>(a + b) * 2</c>; <c>a - (b + c)</c> is <c>(a - b) - c</c>), and terms whose keys tie keep
    /// an order that depends on it too. On a linear chain no rule applies at any level and the per-level stable sorts compose
    /// into the stable sort of the source order, so the level by level result is the canonicalization of the terms.
    /// </para>
    /// <para>
    /// The <see cref="FlattenAttribute"/> declares <c>Add</c> and <c>Subtract</c> only: a negation is not crossed, because
    /// a chain rooted at a negation is not canonicalized level by level (<c>-(a + b)</c> stays as is) and a negated operand
    /// goes through <see cref="AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)"/>, whose result depends
    /// on the grouping. A negation is therefore an operand, which is not a linear term.
    /// </para>
    /// <para>
    /// <b>Preparation.</b> Each term goes through <see cref="PrepareExpression"/> (the transformation followed by the
    /// <c>NaN</c> fold), exactly as its parent node prepares it level by level, and through
    /// <see cref="CollectAdditiveTerms"/>, as the canonicalization of the root collects it.
    /// </para>
    /// <para>
    /// <b>Derived simplifiers.</b> The rule is <see langword="private"/>: the plan of a derived simplifier does not hold
    /// it, so a subclass keeps the level by level treatment, with its own <see cref="PrepareExpression"/>,
    /// <see cref="FinalizeExpression"/> and rules.
    /// </para>
    /// <para>
    /// <b>Policies.</b> The operands of a linear chain are inert, so the effect gate admits every rule on it under every
    /// <see cref="Options"/> and the result does not depend on the policy.
    /// </para>
    /// <para>
    /// <b>Anchored chains (mission C2).</b> The admission also accepts, under the historical admission only, a chain whose
    /// terms are linear but one, the <em>anchor</em>, a call that is not inert (<see cref="IsAnchorTerm"/>), held by a node of
    /// the spine: every crossed node from the root down to it contains it. Such a chain goes to
    /// <see cref="FlattenAnchoredChain"/>; a linear chain holds no anchor.
    /// </para>
    /// <para>
    /// <b>Spine and factorable chains (missions C3b, C3c).</b> The admission records, in the operation's session, the root of a
    /// spine or factorable chain it admitted; the rule invoked right after it on that root consumes the record and gives the
    /// chain to <see cref="FlattenSpineChain"/> or <see cref="FlattenFactorableChain"/>. The linear and anchored chains are
    /// canonicalized without merging anything (<see cref="AdditiveFactoring.None"/>): their terms are proven distinct.
    /// </para>
    /// </remarks>
    [Flatten(ExpressionType.Add, ExpressionType.Subtract)]
    [CacheSubFlatten(ExpressionType.Multiply)]
    private Expression? FlattenAdditiveChain(Expression source, FlattenedTerm[] terms, FlattenRuleDispatcher dispatcher)
    {
        // Mission C3b: the admission, which ran just before the extraction in the same operation, recognized a spine chain (its
        // terms are linear terms, so the test below would take it for a linear chain). The root lives in the operation's
        // session, which a nested operation detaches and whose exit releases it (ExpressionResourceBudget.Session).
        // Mission M4: the factored form of a polynomial chain the admission recognized just before.
        if (t_admittedPolynomialRoot is not null && TryTakeAdmittedPolynomial(source) is { } polynomial) return polynomial;

        if (ExpressionResourceBudget.ActiveSession is { } session)
        {
            if (session.AdmittedSpineRoot is { } spineRoot)
            {
                session.AdmittedSpineRoot = null;
                if (ReferenceEquals(spineRoot, source)) return FlattenSpineChain((BinaryExpression)source);
            }

            // Mission C3c: a factorable chain, recognized the same way.
            if (session.AdmittedFactorableRoot is { } factorableRoot)
            {
                session.AdmittedFactorableRoot = null;
                if (ReferenceEquals(factorableRoot, source)) return FlattenFactorableChain(source, terms);
            }

            // §16: a grouped quotient chain, recognized the same way (its terms are terms of a linear chain).
            if (session.AdmittedGroupedQuotientRoot is { } groupedRoot)
            {
                session.AdmittedGroupedQuotientRoot = null;
                if (ReferenceEquals(groupedRoot, source)) return FlattenGroupedQuotientChain((BinaryExpression)source, terms, dispatcher);
            }
        }

        foreach (FlattenedTerm term in terms)
        {
            if (!IsLinearChainTerm(term.Operand, source.Type)) return FlattenAnchoredChain((BinaryExpression)source, dispatcher);
        }

        var signedTerms = new List<(Expression Term, bool IsNegative)>(terms.Length);
        foreach (FlattenedTerm term in terms)
        {
            // Mission C3a: the prepared term is the end of this instance's treatment of the operand (LocallySimplified).
            Expression prepared = PrepareExpression(term.Operand);
            RecordLocallySimplified(prepared);
            CollectAdditiveTerms(signedTerms, prepared, term.Operation == ExpressionType.Subtract);
        }

        // Flatten C1: the common divisor of the coefficients of the chain (§46).
        if (TryFactorLinearChainDivisor(signedTerms, source.Type) is { } factored) return factored;
        return CanonicalizeAdditiveTerms(signedTerms, source.Type, recordMetadata: false, AdditiveFactoring.None);
    }

    /// <summary>
    /// Simplifies an <em>anchored chain</em> admitted by <see cref="FlattenAdmission"/> (Flatten mission C2): the crossed nodes
    /// from the root down to the node that holds the anchor (the <em>segment</em>) are simplified at once, from the operands of
    /// the segment in source order; the other operand of the anchor's node, when it is crossed, is a linear chain prepared as
    /// a unit, as the level by level treatment prepares it.
    /// </summary>
    /// <param name="root">The raw root of the chain.</param>
    /// <param name="dispatcher">The dispatcher of the chain's group, which runs the additive signature rules of a level.</param>
    /// <returns>The result the level by level treatment gives for <paramref name="root"/>.</returns>
    /// <remarks>
    /// <para>
    /// <b>Why it is the level by level result.</b> Every node of the segment contains the anchor, so, once its operands are
    /// prepared, one of them holds the prepared anchor. When that form is not inert, the effect gate
    /// (<see cref="AllowsRules"/>) refuses every rule of every node of the segment, and the historical admission runs no
    /// audited rule outside it, so each level is only its finalization, <see cref="CanonicalizeAdditiveExpression"/> of its
    /// two prepared operands. Those canonicalizations compose (docs/expressions/SimplifierFlatten.md §10): the anchor, and
    /// with it every term reading mutable state when the anchor is observable, is pinned and keeps its source order; the
    /// other terms are distinct linear terms, whose stable sorts compose as on a linear chain, with at most two constants,
    /// aggregated once. The result is therefore <see cref="CanonicalizeAdditiveTerms"/> of the collected operands of the
    /// segment, in source order. The <c>NaN</c> fold of each intermediate result changes nothing: no operand of a level is a
    /// <c>NaN</c> constant.
    /// </para>
    /// <para>
    /// <b>Order and user code.</b> The operands are prepared once each, in source order, as the levels prepare them; the
    /// levels only interleave their canonicalizations, which run no user code here (the anchor is pinned, so never keyed,
    /// grouped or compared; the effect analysis and the rebuilt nodes read only runtime reflection objects), and the
    /// preparation of a linear term runs none either: the observable order of evaluations and of user code is the level by
    /// level one.
    /// </para>
    /// <para>
    /// <b>Fallback.</b> When the prepared anchor turns out to be inert, additive, or no longer a call of a runtime method
    /// (a rule rewrote it), the levels are run one by one on the prepared operands, from the anchor's node up, through the
    /// prepared-operand entry of the engine, each child result going through the <c>NaN</c> fold as its parent's preparation
    /// does: exactly the historical treatment, without preparing anything twice.
    /// </para>
    /// <para>
    /// <b>Budgets.</b> The walk that collects the segment counts one structural visit per node, like every structural walk
    /// of the engine; a refusal in the middle of it leaves nothing behind (only local lists are built).
    /// </para>
    /// </remarks>
    private Expression FlattenAnchoredChain(BinaryExpression root, FlattenRuleDispatcher dispatcher)
    {
        Type type = root.Type;
        var nodes = new List<BinaryExpression>();
        var operands = new List<(Expression Operand, bool IsNegative, int Node)>();
        var suffix = new List<(Expression Operand, bool IsNegative, int Node)>();
        BinaryExpression node = root;
        while (true)
        {
            // A walk of its own (the admission and the extraction counted theirs): one structural visit per segment node.
            ExpressionResourceBudget.ConsumeStructuralVisit();
            int index = nodes.Count;
            nodes.Add(node);
            bool negativeRight = node.NodeType == ExpressionType.Subtract;
            BinaryExpression? left = AsCrossedAdditiveNode(node.Left);
            BinaryExpression? right = AsCrossedAdditiveNode(node.Right);
            if ((left is null && !IsLinearChainTerm(node.Left, type)) || (right is null && !IsLinearChainTerm(node.Right, type)))
            {
                // The anchor's node: both operands, in their order (a crossed one is a linear chain, prepared as a unit).
                operands.Add((node.Left, false, index));
                operands.Add((node.Right, negativeRight, index));
                break;
            }

            // A spine node: its term comes before the deeper operands when the spine goes right, after them when it goes left.
            if (left is not null)
            {
                suffix.Add((node.Right, negativeRight, index));
                node = left;
            }
            else
            {
                operands.Add((node.Left, false, index));
                node = right!;
            }
        }

        for (int i = suffix.Count - 1; i >= 0; i--) operands.Add(suffix[i]);

        var prepared = new Expression[operands.Count];
        for (int i = 0; i < prepared.Length; i++)
        {
            prepared[i] = PrepareExpression(operands[i].Operand);
            RecordLocallySimplified(prepared[i]);
        }

        FlattenAdmissionStatistics? statistics = t_admissionStatistics;
        int anchor = operands.FindIndex(operand => operand.Node == nodes.Count - 1 && IsAnchorTerm(operand.Operand));
        Expression preparedAnchor = prepared[anchor];
        if (statistics is not { ForceAnchoredFallback: true }
            && preparedAnchor is MethodCallExpression { Method: var method }
            && ExpressionReflectionProvenance.IsRuntime(method)
            && !ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(preparedAnchor)))
        {
            if (statistics is not null) statistics.AnchoredCanonicalizations++;
            var signedTerms = new List<(Expression Term, bool IsNegative)>(prepared.Length);
            for (int i = 0; i < prepared.Length; i++) CollectAdditiveTerms(signedTerms, prepared[i], operands[i].IsNegative);
            return CanonicalizeAdditiveTerms(signedTerms, type, recordMetadata: false, AdditiveFactoring.None);
        }

        if (statistics is not null) statistics.AnchoredFallbacks++;
        return TransformSegmentLevelByLevel(nodes, operands, prepared, dispatcher);
    }

    /// <summary>
    /// The fallback of <see cref="FlattenAnchoredChain"/>: runs the nodes of the segment one by one on their prepared
    /// operands, from the anchor's node up to the root, as the level by level treatment runs them once their operands are
    /// prepared (<see cref="TransformLevel"/>, then the <c>NaN</c> fold that the parent's <see cref="PrepareExpression"/>
    /// applies to each child result).
    /// </summary>
    /// <param name="nodes">The nodes of the segment, root first; the last one holds the anchor.</param>
    /// <param name="operands">The operands of the segment in source order, with the index of the node that holds each.</param>
    /// <param name="prepared">The prepared operands, in the same order.</param>
    /// <param name="dispatcher">The dispatcher of the chain's group.</param>
    /// <returns>The result of the root.</returns>
    private Expression TransformSegmentLevelByLevel(List<BinaryExpression> nodes, List<(Expression Operand, bool IsNegative, int Node)> operands, Expression[] prepared, FlattenRuleDispatcher dispatcher)
    {
        // Every node but the anchor's holds one prepared operand; the anchor's node holds two, in source order.
        var held = new Expression?[nodes.Count];
        Expression? anchorLeft = null, anchorRight = null;
        for (int i = 0; i < operands.Count; i++)
        {
            int index = operands[i].Node;
            if (index < nodes.Count - 1) held[index] = prepared[i];
            else if (anchorLeft is null) anchorLeft = prepared[i];
            else anchorRight = prepared[i];
        }

        Expression result = TransformLevel(dispatcher, nodes[^1], anchorLeft!, anchorRight!);
        for (int index = nodes.Count - 2; index >= 0; index--)
        {
            Expression child = FoldNaNOperand(result);
            BinaryExpression node = nodes[index];
            result = ReferenceEquals(node.Left, nodes[index + 1])
                ? TransformLevel(dispatcher, node, child, held[index]!)
                : TransformLevel(dispatcher, node, held[index]!, child);
        }

        return result;
    }

    /// <summary>
    /// One level of <see cref="TransformSegmentLevelByLevel"/>: the node rebuilt from its prepared operands as the traversal
    /// rebuilds it, the additive signature rules through the group's <paramref name="dispatcher"/> (the very candidates, admission
    /// and invocation of the traversal), then, when none applies, <see cref="FinalizeExpression"/> on the rebuilt node and its
    /// operands. A rule's result, <see langword="null"/> included, is the result of the level, as in the traversal.
    /// </summary>
    /// <param name="dispatcher">The dispatcher of the chain's group.</param>
    /// <param name="node">The raw node of the level.</param>
    /// <param name="left">Its prepared left operand.</param>
    /// <param name="right">Its prepared right operand.</param>
    /// <returns>The result of the level.</returns>
    private Expression TransformLevel(FlattenRuleDispatcher dispatcher, BinaryExpression node, Expression left, Expression right)
    {
        BinaryExpression rebuilt = CopyBinaryExpression(node, left, right);
        return dispatcher(rebuilt, out Expression? result) ? result! : FinalizeExpression(rebuilt, [rebuilt.Left, rebuilt.Right]);
    }

    /// <summary>
    /// Whether <paramref name="term"/> may be the anchor of an anchored chain (Flatten mission C2): a static call of a runtime
    /// method whose execution is not inert for the effect analysis (an unknown method, or a function of the allow-list that
    /// may throw). By type tests and runtime reflection only: the provenance of the method is checked before any of its
    /// members is read (S5 A-10), so a custom reflection object is never an anchor, and the type of such a call is never user
    /// code. Its arguments are not read: they are prepared with the call.
    /// </summary>
    /// <param name="term">A term of a chain that is not linear.</param>
    /// <returns><see langword="true"/> for an anchor.</returns>
    private static bool IsAnchorTerm(Expression term)
        => term is MethodCallExpression { Object: null } call
            && ExpressionReflectionProvenance.IsRuntime(call.Method)
            && !ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.MethodEffects(call.Method));

    /// <summary>
    /// Admits to <see cref="FlattenAdditiveChain"/> the linear chains (<see cref="IsLinearChain"/>), under the historical
    /// admission the anchored chains (Flatten mission C2), and the spine chains a repetition refuses as linear chains
    /// (<see cref="IsSpineChain"/>, mission C3b), for the built-in simplifier; a derived simplifier, whose plan does not hold
    /// that rule, keeps the effect gate for its own flatten rules.
    /// </summary>
    /// <param name="root">The raw root of a chain.</param>
    /// <returns>
    /// <see cref="ExpressionRuleRejection.None"/> for an admitted chain, <see cref="ExpressionRuleRejection.ChainNotAdmitted"/>
    /// for any other chain of the built-in type; the answer of the effect gate for a derived simplifier.
    /// </returns>
    /// <remarks>
    /// The effect gate is not asked for the built-in type: a linear chain only holds parameters, primitive constants and
    /// ordinary products of them under ordinary operators of a type that cannot throw, a subset of what
    /// <see cref="ExpressionEffectAnalysis.HasInertOperands"/> proves inert, and an anchored chain is treated exactly as the
    /// gate refusing every one of its levels would treat it (<see cref="FlattenAnchoredChain"/>). The gate would analyze the
    /// operands of the root recursively (one more walk per chain, and a chain depth bounded by the execution stack), whereas the test of a linear
    /// chain is iterative, stops at the first operand that is not linear, and reads framework operators and leaves only.
    /// Deciding here, before the extraction, also keeps a chain that is not linear from being extracted at all: a shared
    /// sub-chain, which holds a parameter twice, is refused when the second occurrence is met.
    /// <para>
    /// <b>Known refusals (mission C1).</b> A refused chain is transformed level by level, and each crossed node below its
    /// root is offered in turn as the root of a chain of its own: when the cause of the refusal lies deep in a long chain,
    /// every level walked down to it again (quadratic in the depth). A refusal is inherited by every chain that contains its
    /// cause (<see cref="IsLinearChain"/>), so the walk that finds it records, in the operation's table
    /// (<see cref="ExpressionResourceBudget.Session.FlattenRefusals"/>), the crossed nodes below the root that contain the
    /// cause; such a node, offered later, is refused by one lookup instead of a walk. Nothing else is recorded: an admitted
    /// chain says nothing about a larger one, and a node that does not contain the cause is walked as before. The table
    /// lives as long as the outermost operation of the thread, like the effect table.
    /// </para>
    /// <para>
    /// <b>Spine chains (mission C3b).</b> A repetition (a repeated parameter or coefficient, a coefficient equal to a constant)
    /// only refuses the linear family. Such a chain is then tested as a spine chain; a refused one is recorded only down to the
    /// shallower of the depths the two walks prove, so that every recorded node is refused by both families.
    /// </para>
    /// <para>
    /// <b>Factorable chains (mission C3c).</b> Inside an operation, a chain the linear family refuses is tested as a factorable
    /// chain (<see cref="IsFactorableChain"/>), whose result is the global factoring of all its terms
    /// (<see cref="FlattenFactorableChain"/>). Its terms include the linear terms, so it supersedes the spine family, which is
    /// tested only when the factorable family is switched off (<see cref="FactorableChainsDisabled"/>, audits and tests). A
    /// refused chain is recorded down to the shallower of the linear and factorable depths.
    /// </para>
    /// </remarks>
    internal override ExpressionRuleRejection FlattenAdmission(Expression root)
    {
        if (GetType() != typeof(ExpressionSimplifier)) return base.FlattenAdmission(root);
        if (root is not BinaryExpression binary) return ExpressionRuleRejection.ChainNotAdmitted;

        // Mission FLATTEN-MULT-GLOBAL: the multiplicative group has an admission of its own (the additive counters are not touched).
        if (binary.NodeType is ExpressionType.Multiply or ExpressionType.Divide) return MultiplicativeFlattenAdmission(binary);

        FlattenAdmissionStatistics? statistics = t_admissionStatistics;
        if (statistics is not null) statistics.Admissions++;
        ExpressionResourceBudget.Session? session = ExpressionResourceBudget.ActiveSession;
        if (session?.FlattenRefusals is { } refusals && refusals.Contains(binary))
        {
            // The lookup replaces a walk of at least one node: it is counted as one.
            ExpressionResourceBudget.ConsumeStructuralVisit();
            if (statistics is not null)
            {
                statistics.KnownRefusals++;
                statistics.Causes[(int)FlattenRefusalCause.KnownRefusal]++;
            }

            return ExpressionRuleRejection.ChainNotAdmitted;
        }

        // An anchored chain is refused under an explicit policy (its audited rules may run outside the gate), and so is every
        // spine node down to its anchor, which the table of such refusals records for the instances of such a policy.
        if (!_usesHistoricalAdmission && session?.FlattenAnchoredRefusals is { } anchoredRefusals && anchoredRefusals.Contains(binary))
        {
            ExpressionResourceBudget.ConsumeStructuralVisit();
            if (statistics is not null)
            {
                statistics.KnownRefusals++;
                statistics.Causes[(int)FlattenRefusalCause.KnownRefusal]++;
            }

            return ExpressionRuleRejection.ChainNotAdmitted;
        }

        // Mission M4 (opt-in, §47): a polynomial in one parameter that splits is admitted first; nothing is read when it is off.
        if (t_polynomialFactoringEnabled && session is not null && TryAdmitPolynomialChain(binary)) return ExpressionRuleRejection.None;

        bool admissible = IsLinearChain(binary, statistics, out ChainRefusal refusal, out int anchorDepth);

        // Mission C3c: a chain whose terms are all factorable is simplified at once by the global factoring. Its terms include
        // the linear terms, so the spine family (linear terms only) never admits a chain it refuses, and is not tested. Like
        // the spine family, it is admitted only inside an operation, whose session carries the decision to the rule.
        if (!admissible && session is not null && !t_factorableChainsDisabled)
        {
            // Review of #746: a node below a refused root, down to its cause, is refused by one lookup. The common table is not enough: the
            // linear family refuses p1*(a + b) + p2*(a + b) + ... at the root itself, so nothing is proven for every family at once.
            int factorableRefusalDepth;
            if (session.FlattenFactorableRefusals is { } factorableRefusals && factorableRefusals.Contains(binary))
            {
                ExpressionResourceBudget.ConsumeStructuralVisit();
                if (statistics is not null) statistics.KnownFactorableRefusals++;
                factorableRefusalDepth = 0;
            }
            else if (IsFactorableChain(binary, statistics, out factorableRefusalDepth))
            {
                if (statistics is not null) statistics.Factorable++;
                session.AdmittedFactorableRoot = binary;
                return ExpressionRuleRejection.None;
            }
            else if (factorableRefusalDepth > refusal.Depth)
            {
                RecordSpineRefusals(binary, factorableRefusalDepth, session.FlattenFactorableRefusals ??= new ExpressionNodeSet(), statistics);
            }

            // A node is a known refusal only if every family refuses it: down to the shallower of the two proven depths.
            refusal = refusal with { Depth = Math.Min(refusal.Depth, factorableRefusalDepth) };
        }
        // A spine chain is admitted only inside an operation, whose session carries the decision to the rule; outside one (a
        // direct call of the admission) the repetition keeps refusing the chain.
        else if (!admissible && IsRepetition(refusal.Cause) && session is not null)
        {
            // Mission C3b: a repetition only refuses the linear family; the spine family tolerates it where no rule can apply.
            // A node below a refused spine root, down to its cause, is refused by one lookup instead of another spine walk.
            int spineRefusalDepth;
            if (session.FlattenSpineRefusals is { } spineRefusals && spineRefusals.Contains(binary))
            {
                ExpressionResourceBudget.ConsumeStructuralVisit();
                if (statistics is not null) statistics.KnownSpineRefusals++;
                spineRefusalDepth = 0;
            }
            else if (IsSpineChain(binary, statistics, out spineRefusalDepth))
            {
                if (statistics is not null) statistics.Spine++;
                session.AdmittedSpineRoot = binary;
                return ExpressionRuleRejection.None;
            }
            else if (spineRefusalDepth > 0)
            {
                RecordSpineRefusals(binary, spineRefusalDepth, session.FlattenSpineRefusals ??= new ExpressionNodeSet(), statistics);
            }

            // A node is a known refusal only if every family refuses it: down to the shallower of the two proven depths.
            refusal = refusal with { Depth = Math.Min(refusal.Depth, spineRefusalDepth) };
        }

        // §16: a subtracted group only refuses the linear family; a chain of linear terms and quotients that subtracts groups is
        // a grouped quotient chain. Every other linear refusal is a refusal of that family too (its conditions are those of a
        // linear chain, with at most one constant and no anchor), so the test runs only after this one, inside an operation.
        if (!admissible && refusal.Cause == FlattenRefusalCause.SubtractedGroup && session is not null && !t_groupedQuotientChainsDisabled)
        {
            if (TryAdmitGroupedQuotientChain(binary, session, statistics, out int groupedRefusalDepth)) return ExpressionRuleRejection.None;

            // A node is a known refusal only if every family refuses it: down to the shallower of the proven depths.
            refusal = refusal with { Depth = Math.Min(refusal.Depth, groupedRefusalDepth) };
        }

        if (admissible && anchorDepth >= 0 && !_usesHistoricalAdmission)
        {
            if (statistics is not null) statistics.Causes[(int)FlattenRefusalCause.AnchoredUnderPolicy]++;
            if (anchorDepth > 0 && session is not null) RecordAnchoredSpine(binary, anchorDepth, session, statistics);
            return ExpressionRuleRejection.ChainNotAdmitted;
        }

        if (statistics is not null)
        {
            if (!admissible) statistics.Causes[(int)refusal.Cause]++;
            else if (anchorDepth >= 0) statistics.Anchored++;
            else statistics.Accepted++;
        }

        if (!admissible && refusal.Depth > 0 && session is not null) RecordRefusedSpine(binary, refusal, ref session.FlattenRefusals, statistics);
        return admissible ? ExpressionRuleRejection.None : ExpressionRuleRejection.ChainNotAdmitted;
    }

    /// <summary>
    /// Records, for the instances of an explicit policy, the spine nodes of an anchored chain from index <c>1</c> down to its
    /// anchor's node (<paramref name="depth"/>): each of them roots an anchored chain too (its terms are terms of the root and
    /// its anchor lies on its spine), which such an instance refuses.
    /// </summary>
    /// <param name="root">The anchored root, refused under the policy.</param>
    /// <param name="depth">The spine index of the anchor's node (at least one).</param>
    /// <param name="session">The session of the running operation, which owns the table.</param>
    /// <param name="statistics">The opt-in counters of the thread, or <see langword="null"/>.</param>
    private void RecordAnchoredSpine(BinaryExpression root, int depth, ExpressionResourceBudget.Session session, FlattenAdmissionStatistics? statistics)
    {
        ExpressionNodeSet refusals = session.FlattenAnchoredRefusals ??= new ExpressionNodeSet();
        BinaryExpression node = root;
        for (int index = 1; index <= depth; index++)
        {
            ExpressionResourceBudget.ConsumeStructuralVisit();
            node = AsCrossedAdditiveNode(node.Left) ?? AsCrossedAdditiveNode(node.Right)!;
            bool added = refusals.Add(node);
            if (statistics is not null)
            {
                statistics.RecordingVisits++;
                if (added) statistics.RecordedRefusals++;
            }
        }
    }

    /// <summary>
    /// Records as refused the crossed nodes of the spine of <paramref name="root"/> (see <see cref="IsLinearChain"/>) whose
    /// chain contains the cause of <paramref name="refusal"/>: every spine node from index <c>1</c> down to the smallest
    /// spine index involved in the refusal, so that each of them, offered later as a root, is refused by one lookup.
    /// </summary>
    /// <param name="root">The refused root.</param>
    /// <param name="refusal">The refusal reported by the walk; its depth is at least one.</param>
    /// <param name="refusals">
    /// The table of the running operation's session that receives the nodes, created on first use: the shared table of the
    /// refusals of every family, or the table of one family (§16).
    /// </param>
    /// <param name="statistics">The opt-in counters of the thread, or <see langword="null"/>.</param>
    /// <returns>The spine index of the deepest node recorded, <c>0</c> when none was: every node down to it is proven refused.</returns>
    /// <remarks>
    /// <para>
    /// The pass follows the spine from the root, with one structural visit per node, and stops at the first of: the spine
    /// index reported by the walk (the refusing node for a local cause or a repetition, the first constant for a third one);
    /// the first node that holds an earlier occurrence of the repeated key (<see cref="HoldsOccurrence"/>; the node at index
    /// <c>i</c> is recorded before its own terms are tested, since an occurrence at an index at least <c>i</c> lies in its
    /// chain); the first node with two crossed operands, whose chain holds everything the walk visited afterwards. A node
    /// with a single crossed operand leads to it, as in the walk.
    /// </para>
    /// <para>
    /// Finding the earlier occurrence here, only on a refusal, keeps the sets of the walk free of any bookkeeping (an
    /// admitted chain allocates exactly what it did before). Only spine nodes and the linear terms the walk already accepted
    /// are read, by type tests and framework properties. Every recorded node is a proven refusal, so an exception (a budget
    /// refusal) in the middle of the pass leaves a correct table.
    /// </para>
    /// </remarks>
    private int RecordRefusedSpine(BinaryExpression root, in ChainRefusal refusal, ref ExpressionNodeSet? refusals, FlattenAdmissionStatistics? statistics)
    {
        if (refusal.Key is not null && HoldsOccurrence(root, refusal)) return 0;

        refusals ??= new ExpressionNodeSet();
        BinaryExpression node = root;
        for (int index = 1; index <= refusal.Depth; index++)
        {
            BinaryExpression? left = AsCrossedAdditiveNode(node.Left);
            BinaryExpression? right = AsCrossedAdditiveNode(node.Right);
            if (left is not null && right is not null) return index - 1;

            ExpressionResourceBudget.ConsumeStructuralVisit();
            node = (left ?? right)!;
            bool added = refusals.Add(node);
            if (statistics is not null)
            {
                statistics.RecordingVisits++;
                if (added) statistics.RecordedRefusals++;
            }

            if (refusal.Key is not null && HoldsOccurrence(node, refusal)) return index;
        }

        return refusal.Depth;
    }

    /// <summary>
    /// Whether a term of <paramref name="node"/> (an operand that is not crossed) holds an occurrence of the key of a
    /// repetition: the parameter, as a term or as a factor; the coefficient value; or, for a coefficient equal to a constant,
    /// that value as a coefficient or as a constant term.
    /// </summary>
    /// <param name="node">A spine node whose terms the walk accepted as linear.</param>
    /// <param name="refusal">A refusal by repetition, with its key.</param>
    /// <returns><see langword="true"/> when one of its terms holds the key.</returns>
    private bool HoldsOccurrence(BinaryExpression node, in ChainRefusal refusal)
        => (AsCrossedAdditiveNode(node.Left) is null && TermHolds(node.Left, refusal))
            || (AsCrossedAdditiveNode(node.Right) is null && TermHolds(node.Right, refusal));

    /// <summary>Whether the linear term <paramref name="term"/> holds the key of <paramref name="refusal"/> (see <see cref="HoldsOccurrence"/>).</summary>
    /// <param name="term">A term accepted by <see cref="IsLinearTerm"/>.</param>
    /// <param name="refusal">A refusal by repetition, with its key.</param>
    /// <returns><see langword="true"/> when the term holds the key.</returns>
    /// <remarks>Keys are compared as the sets of the walk compare them (<see cref="object.Equals(object?, object?)"/>).</remarks>
    private static bool TermHolds(Expression term, in ChainRefusal refusal)
    {
        object key = refusal.Key!;
        return (refusal.Cause, term) switch
        {
            (FlattenRefusalCause.RepeatedParameter, ParameterExpression parameter) => ReferenceEquals(parameter, key),
            (FlattenRefusalCause.RepeatedParameter, BinaryExpression product) => ReferenceEquals(product.Left, key) || ReferenceEquals(product.Right, key),
            (FlattenRefusalCause.RepeatedCoefficient, BinaryExpression product) => FactorHolds(product.Left, key) || FactorHolds(product.Right, key),
            (FlattenRefusalCause.CoefficientEqualsConstant, ConstantExpression constant) => Equals(CoefficientMagnitude(constant.Value!), key),
            (FlattenRefusalCause.CoefficientEqualsConstant, BinaryExpression product) => FactorHolds(product.Left, key) || FactorHolds(product.Right, key),
            _ => false,
        };
    }

    /// <summary>Whether a factor of a linear product is a constant coefficient of value <paramref name="key"/>.</summary>
    /// <param name="factor">A parameter or a constant.</param>
    /// <param name="key">A boxed primitive value.</param>
    /// <returns><see langword="true"/> for a constant of that value.</returns>
    private static bool FactorHolds(Expression factor, object key) => factor is ConstantExpression constant && Equals(CoefficientMagnitude(constant.Value!), key);

    /// <summary>
    /// Why <see cref="IsLinearChain"/> refused a chain, and where: data only.
    /// </summary>
    /// <param name="Cause">The cause.</param>
    /// <param name="Depth">
    /// The spine index of the deepest node known to contain the cause: the refusing node for a local cause, the first
    /// constant for a third one, and for a repetition the refusing node, an upper bound of the earlier occurrence; <c>0</c>
    /// when only the root is known to be refused.
    /// </param>
    /// <param name="Key">The repeated key (a parameter or a boxed coefficient value) for a repetition, otherwise <see langword="null"/>.</param>
    private readonly record struct ChainRefusal(FlattenRefusalCause Cause, int Depth, object? Key);

    /// <summary>The opt-in admission counters of this thread (<see cref="AdmissionStatistics"/>).</summary>
    [ThreadStatic]
    private static FlattenAdmissionStatistics? t_admissionStatistics;

    /// <summary>Backing field of <see cref="FactorableChainsDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_factorableChainsDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the admission skips the factorable family (mission C3c): audits and tests only,
    /// so that the families it supersedes (the spine chains of mission C3b) stay testable as the reference and the fallback
    /// they are. <see langword="false"/> by default.
    /// </summary>
    internal static bool FactorableChainsDisabled
    {
        get => t_factorableChainsDisabled;
        set => t_factorableChainsDisabled = value;
    }

    /// <summary>Backing field of <see cref="RefusedChainFinishingDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_refusedChainFinishingDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the boundary of a refused chain is left as the levels built it (mission C3c,
    /// <see cref="FinishRefusedChain"/>): audits and tests only, so that the result of <c>master</c> <c>523fc708</c> stays
    /// available as the reference of the boundary finishing. <see langword="false"/> by default.
    /// </summary>
    internal static bool RefusedChainFinishingDisabled
    {
        get => t_refusedChainFinishingDisabled;
        set => t_refusedChainFinishingDisabled = value;
    }

    /// <summary>Backing field of <see cref="RefusedSuffixFinishingDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_refusedSuffixFinishingDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the boundary finishing of a refused chain stops at the whole-chain test (mission
    /// M4, <see cref="FinishRefusedSuffix"/>): audits and tests only, so that the result of <c>master</c> <c>48ae9be3</c> stays
    /// available as the reference of the suffix finishing. <see langword="false"/> by default.
    /// </summary>
    internal static bool RefusedSuffixFinishingDisabled
    {
        get => t_refusedSuffixFinishingDisabled;
        set => t_refusedSuffixFinishingDisabled = value;
    }

    /// <summary>Backing field of <see cref="RefusedBinaryFinishingDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_refusedBinaryFinishingDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the boundary finishing of a refused chain stops after the suffix finishing (mission
    /// B, <see cref="FinishRefusedBinaryPair"/>): audits and tests only, so that the result of <c>master</c> <c>7664b9ca</c> stays
    /// available as the reference of the binary pair finishing. <see langword="false"/> by default.
    /// </summary>
    internal static bool RefusedBinaryFinishingDisabled
    {
        get => t_refusedBinaryFinishingDisabled;
        set => t_refusedBinaryFinishingDisabled = value;
    }

    /// <summary>Backing field of <see cref="MultiplicativeDagGuardDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_multiplicativeDagGuardDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the multiplicative DAG guards are off (mission "multiplicative DAG resource
    /// bounds", <c>docs/expressions/SimplifierFlatten.md</c> §24): the factorable product test walks every occurrence and the
    /// multiplicative factor collection consumes no structural visit, as on <c>master</c> <c>01f7a453</c>. Audits and tests
    /// only, so that the reference stays available. <see langword="false"/> by default.
    /// </summary>
    internal static bool MultiplicativeDagGuardDisabled
    {
        get => t_multiplicativeDagGuardDisabled;
        set => t_multiplicativeDagGuardDisabled = value;
    }

    /// <summary>
    /// Gets or sets the admission counters of this thread: audits and benchmarks only. While <see langword="null"/> (the
    /// default), the admission reads this field once per chain root and records nothing.
    /// </summary>
    internal static FlattenAdmissionStatistics? AdmissionStatistics
    {
        get => t_admissionStatistics;
        set => t_admissionStatistics = value;
    }

    /// <summary>
    /// Whether the additive chain rooted at <paramref name="root"/> is a linear chain, the family on which the level by
    /// level treatment provably ends with the canonicalization of all the terms, or an anchored chain (Flatten mission C2):
    /// the same conditions over every term but one, the anchor (<see cref="TryAnchor"/>), reported by
    /// <paramref name="anchorDepth"/>. The conditions of a linear chain:
    /// </summary>
    /// <param name="root">The raw root of the chain: a crossed <c>Add</c> or <c>Subtract</c> node.</param>
    /// <param name="statistics">The opt-in counters of the thread, or <see langword="null"/>.</param>
    /// <param name="refusal">
    /// Receives, for a refused chain, its cause and where it lies on the spine (see the remarks); the default value for an
    /// admitted chain.
    /// </param>
    /// <param name="anchorDepth">Receives the spine index of the anchor's node for an anchored chain; <c>-1</c> otherwise.</param>
    /// <returns><see langword="true"/> for a linear or an anchored chain.</returns>
    /// <remarks>
    /// <list type="bullet">
    /// <item>the chain has one of the types of <see cref="IsFlattenedChainType"/> and every crossed node is an ordinary
    /// operator;</item>
    /// <item>no subtraction has a crossed right operand (<see cref="SubstractionWithAddition"/> and
    /// <see cref="SubstractionWithSubstraction"/> return an uncanonicalized difference and reorder its terms), and no
    /// crossed node has two constant operands (constant folding, and the zero identities that follow a zero sum);</item>
    /// <item>every term is a parameter, a finite non-zero constant, or the product of a parameter by another parameter or
    /// by a finite constant other than <c>0</c>, <c>1</c> and <c>-1</c> (<see cref="IsLinearTerm"/>), or, in a chain of
    /// <see cref="double"/> or <see cref="float"/>, the quotient of a parameter by a parameter (<see cref="IsLinearQuotient"/>,
    /// §15): preparing such a term runs no user code and gives a parameter, a constant, a product or that quotient, never a
    /// sum, a negation or a zero;</item>
    /// <item>no parameter occurs twice in the chain but a denominator, which may divide several quotients and is never a
    /// term, a factor or a numerator; the constant coefficients differ from each other and from the constant terms: the factor
    /// comparisons of <see cref="AdditionOfEqualsElements"/> and <see cref="SubstractionOfEqualsElements"/> then fail at every
    /// level (each operand holds a parameter, as a term, a factor or a numerator, that the other does not hold, the simplifier
    /// never introduces a parameter and never removes one from such a chain), nothing cancels and every group holds one
    /// term;</item>
    /// <item>the chain holds at most two constant terms: level by level, constants are summed only when a level holds two of
    /// them, so with three or more the result depends on the grouping (a floating-point sum rounds according to it, and
    /// when a partial sum is zero the next constant stays alone: <c>((a + 5) - 5) - 3</c> keeps <c>0 - 3</c> where the sum
    /// of the three constants is <c>-3</c>).</item>
    /// </list>
    /// <para>
    /// One iterative walk of the crossed nodes, one structural visit per node, which stops at the first refusal: a chain
    /// whose first operands are not linear costs a few type tests and allocates nothing. The walk is linear in the number of
    /// distinct nodes even on a shared DAG: a shared sub-chain holds a parameter, refused at its second occurrence, or
    /// constants only, refused at its first node with two constant operands. The sets hold
    /// <see cref="ParameterExpression"/> references and boxed primitive values only, so no user
    /// <see cref="object.Equals(object?)"/> or <see cref="object.GetHashCode"/> runs; the first four entries of each are kept
    /// inline, so a chain refused within its first few terms allocates nothing.
    /// </para>
    /// <para>
    /// <b>Inherited refusals (mission C1).</b> Every reason of a refusal is inherited by every chain that contains it: a
    /// <em>local</em> reason (the type, an operator, a term, a constant pair, a subtracted group) belongs to one crossed node,
    /// which a larger chain crosses the same way (the operands of an intrinsic operator have its type); a <em>global</em>
    /// reason (a repeated parameter or coefficient, a coefficient equal to a constant, a third constant) involves terms that a
    /// larger chain holds too, and the sets only grow. The walk therefore reports where the cause lies. The <em>spine</em> of
    /// the chain is the path the walk follows from the root while every node has a single crossed operand, up to the first
    /// node with two (whose subtree holds everything the walk visits afterwards); the spine index of a node is its position
    /// on that path, and every node visited past the first branching node gets the index of that node. A spine node at index
    /// <c>i</c> contains every operand met at an index at least <c>i</c>, so the spine nodes down to the smallest index
    /// involved in a refusal have a chain that contains its cause: the index of the refusing node for a local reason, of the
    /// first constant for a third one, of the earlier occurrence for a repetition (which <see cref="RecordRefusedSpine"/>
    /// finds, the walk reporting the repeated key and the index of the refusing node).
    /// </para>
    /// </remarks>
    private bool IsLinearChain(BinaryExpression root, FlattenAdmissionStatistics? statistics, out ChainRefusal refusal, out int anchorDepth)
    {
        anchorDepth = -1;
        Type type = root.Type;
        if (!IsFlattenedChainType(type))
        {
            refusal = new ChainRefusal(FlattenRefusalCause.ChainType, 0, null);
            return false;
        }

        if (statistics is not null) statistics.Walks++;
        var operands = new LinearChainOperands();
        Stack<BinaryExpression>? pending = null;
        BinaryExpression? node = root;
        int depth = 0;
        bool onSpine = true;
        while (node is not null)
        {
            ExpressionResourceBudget.ConsumeStructuralVisit();
            if (statistics is not null)
            {
                statistics.NodesExamined++;
                statistics.DistinctNodes?.Add(node);
            }

            BinaryExpression? left = AsCrossedAdditiveNode(node.Left);
            BinaryExpression? right = AsCrossedAdditiveNode(node.Right);
            if (right is not null && node.NodeType == ExpressionType.Subtract)
            {
                refusal = new ChainRefusal(FlattenRefusalCause.SubtractedGroup, depth, null);
                return false;
            }

            if (node.Left is ConstantExpression && node.Right is ConstantExpression)
            {
                refusal = new ChainRefusal(FlattenRefusalCause.ConstantPair, depth, null);
                return false;
            }

            // The terms first, by type tests: the operator of the node is classified (which makes the framework read the
            // types of its operands) only once both operands are known to be framework nodes.
            bool leftAnchor = left is null && !IsLinearChainTerm(node.Left, type);
            if (leftAnchor && !TryAnchor(node.Left, depth, onSpine, ref anchorDepth, out refusal)) return false;
            bool rightAnchor = right is null && !IsLinearChainTerm(node.Right, type);
            if (rightAnchor && !TryAnchor(node.Right, depth, onSpine, ref anchorDepth, out refusal)) return false;

            if (!IsOrdinaryBinaryArithmetic(node))
            {
                refusal = new ChainRefusal(FlattenRefusalCause.Operator, depth, null);
                return false;
            }

            if (left is null && !leftAnchor && !operands.Add(node.Left, depth, out refusal)) return false;
            if (right is null && !rightAnchor && !operands.Add(node.Right, depth, out refusal)) return false;

            // A left-associated chain, the common shape, never allocates the stack. The spine ends at the first node with two
            // crossed operands: everything the walk visits afterwards belongs to that node.
            if (left is not null && right is not null)
            {
                onSpine = false;
                (pending ??= new Stack<BinaryExpression>()).Push(right);
            }

            node = left ?? right ?? (pending is { Count: > 0 } ? pending.Pop() : null);
            if (onSpine) depth++;
        }

        refusal = default;
        return operands.HasOperands;
    }

    /// <summary>
    /// Accepts <paramref name="term"/>, a term that is not linear, as the anchor of the chain (Flatten mission C2) when it is
    /// an anchor term (<see cref="IsAnchorTerm"/>), the chain has none yet and its node lies on the spine; otherwise reports
    /// the refusal and its spine index.
    /// </summary>
    /// <param name="term">The term.</param>
    /// <param name="depth">The spine index of the node that holds it.</param>
    /// <param name="onSpine">Whether that node lies on the spine (no node above it has two crossed operands).</param>
    /// <param name="anchorDepth">The spine index of the anchor's node, <c>-1</c> while there is none; set when the term is accepted.</param>
    /// <param name="refusal">Receives the refusal, or the default value.</param>
    /// <returns><see langword="true"/> when the term becomes the anchor.</returns>
    /// <remarks>
    /// A refusal is inherited as the other local causes are: a term that is not an anchor term, or an anchor term below the
    /// first node with two crossed operands, refuses every chain that contains it (its spine index); a second anchor term on
    /// the spine refuses the chains that contain both anchors, the spine nodes down to the first one's.
    /// </remarks>
    private static bool TryAnchor(Expression term, int depth, bool onSpine, ref int anchorDepth, out ChainRefusal refusal)
    {
        bool anchorTerm = IsAnchorTerm(term);
        if (anchorTerm && onSpine && anchorDepth < 0)
        {
            anchorDepth = depth;
            refusal = default;
            return true;
        }

        refusal = new ChainRefusal(NonLinearTermCause(term), anchorTerm && onSpine ? anchorDepth : depth, null);
        return false;
    }

    /// <summary>Classifies a term refused by <see cref="IsLinearTerm"/>, by type tests only (an extension node is never read).</summary>
    /// <param name="term">The refused term.</param>
    /// <returns><see cref="FlattenRefusalCause.CallTerm"/> for a call or an invocation, otherwise <see cref="FlattenRefusalCause.NonLinearTerm"/>.</returns>
    private static FlattenRefusalCause NonLinearTermCause(Expression term)
        => term is MethodCallExpression or InvocationExpression ? FlattenRefusalCause.CallTerm : FlattenRefusalCause.NonLinearTerm;

    /// <summary>
    /// Returns <paramref name="node"/> when the chains of <see cref="FlattenAdditiveChain"/> cross it, as the extraction
    /// decides it: a framework <c>Add</c> or <c>Subtract</c> node that <see cref="ExpressionTransformer.CanFlattenThrough"/>
    /// accepts.
    /// </summary>
    /// <param name="node">An operand of a crossed node.</param>
    /// <returns>The crossed node, or <see langword="null"/> when <paramref name="node"/> is a term.</returns>
    private BinaryExpression? AsCrossedAdditiveNode(Expression node)
        => node is BinaryExpression { NodeType: ExpressionType.Add or ExpressionType.Subtract } binary && CanFlattenThrough(binary)
            ? binary
            : null;

    /// <summary>
    /// Whether <paramref name="type"/> is, by reference, a type whose additive chains <see cref="FlattenAdditiveChain"/>
    /// treats: <see cref="double"/>, <see cref="float"/>, <see cref="int"/>, <see cref="long"/>, <see cref="uint"/> and
    /// <see cref="ulong"/>. Their additions and subtractions never throw (<see cref="CanonicalizesOperator"/>).
    /// </summary>
    /// <param name="type">The result type of the root of a chain.</param>
    /// <returns><see langword="true"/> for an accepted type.</returns>
    private static bool IsFlattenedChainType(Type type)
        => ReferenceEquals(type, typeof(double))
            || ReferenceEquals(type, typeof(int))
            || ReferenceEquals(type, typeof(long))
            || ReferenceEquals(type, typeof(float))
            || ReferenceEquals(type, typeof(uint))
            || ReferenceEquals(type, typeof(ulong));

    /// <summary>
    /// Whether <paramref name="operand"/> is a linear term of a chain of <paramref name="type"/>: a parameter, a finite
    /// non-zero constant, or an ordinary product of a parameter by another parameter or by a finite constant other than
    /// <c>0</c>, <c>1</c> and <c>-1</c>. Type tests come first, so an extension node is never read (ETC R4), not even through
    /// the operator of a product: its factors are tested before the operator is classified.
    /// </summary>
    /// <param name="operand">A raw operand of the chain.</param>
    /// <param name="type">The type of the chain.</param>
    /// <returns><see langword="true"/> for a linear term.</returns>
    private static bool IsLinearTerm(Expression operand, Type type) => operand switch
    {
        ParameterExpression parameter => ReferenceEquals(parameter.Type, type),
        ConstantExpression constant => IsLinearConstant(constant, type),
        BinaryExpression { NodeType: ExpressionType.Multiply } product => (product.Left, product.Right) switch
            {
                (ParameterExpression, ParameterExpression) => true,
                (ParameterExpression, ConstantExpression coefficient) => IsLinearCoefficient(coefficient, type),
                (ConstantExpression coefficient, ParameterExpression) => IsLinearCoefficient(coefficient, type),
                _ => false,
            }
            && IsOrdinaryBinaryArithmetic(product)
            && ReferenceEquals(product.Type, type),
        _ => false,
    };

    /// <summary>
    /// Whether <paramref name="operand"/> is a term of a linear chain of <paramref name="type"/>: a linear term
    /// (<see cref="IsLinearTerm"/>) or a linear quotient (<see cref="IsLinearQuotient"/>). The spine family keeps the linear terms
    /// only (<see cref="IsSpineTerm"/>).
    /// </summary>
    /// <param name="operand">A raw operand of the chain.</param>
    /// <param name="type">The type of the chain.</param>
    /// <returns><see langword="true"/> for a term of a linear chain.</returns>
    private static bool IsLinearChainTerm(Expression operand, Type type) => IsLinearTerm(operand, type) || IsLinearQuotient(operand, type);

    /// <summary>
    /// Whether <paramref name="operand"/> is a <em>linear quotient</em> of a chain of <paramref name="type"/> (mission
    /// "trigonometric rule and division chains", <c>docs/expressions/SimplifierFlatten.md</c> §15): an ordinary division of a
    /// parameter by a parameter, in a chain of <see cref="double"/> or <see cref="float"/>, whose division is a field division
    /// that never throws (IEEE-754). No rule prepares such a quotient into anything else (no constant, no negation, no nested
    /// division, no call), and its numerator is a parameter that a linear chain holds nowhere else
    /// (<see cref="LinearChainOperands"/>), so no comparison of the additive rules can succeed on it. A quotient of an
    /// integral type truncates and throws on a zero divisor: it is not a linear quotient. Type tests come first, so an
    /// extension node is never read.
    /// </summary>
    /// <param name="operand">A raw operand of the chain.</param>
    /// <param name="type">The type of the chain.</param>
    /// <returns><see langword="true"/> for a linear quotient.</returns>
    private static bool IsLinearQuotient(Expression operand, Type type)
        => operand is BinaryExpression { NodeType: ExpressionType.Divide, Left: ParameterExpression, Right: ParameterExpression } quotient
            && (ReferenceEquals(type, typeof(double)) || ReferenceEquals(type, typeof(float)))
            && IsOrdinaryBinaryArithmetic(quotient)
            && ReferenceEquals(quotient.Type, type);

    /// <summary>
    /// Whether <paramref name="constant"/> is a finite, non-zero boxed primitive of exactly <paramref name="type"/>: a
    /// constant that neither a zero identity nor the <c>NaN</c> fold rewrites.
    /// </summary>
    /// <param name="constant">A constant term or factor.</param>
    /// <param name="type">The type of the chain.</param>
    /// <returns><see langword="true"/> for such a constant.</returns>
    private static bool IsLinearConstant(ConstantExpression constant, Type type)
        => constant.Value is { } value
            && ReferenceEquals(constant.Type, type)
            && ReferenceEquals(value.GetType(), type)
            && value switch
            {
                double doubleValue => double.IsFinite(doubleValue) && doubleValue != 0,
                float floatValue => float.IsFinite(floatValue) && floatValue != 0,
                _ => !NumericValueEquals(value, 0),
            };

    /// <summary>
    /// Whether <paramref name="constant"/> is a coefficient a product term may hold: a linear constant
    /// (<see cref="IsLinearConstant"/>) other than <c>1</c> and <c>-1</c>, the identities of
    /// <see cref="MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)"/>.
    /// </summary>
    /// <param name="constant">A constant factor.</param>
    /// <param name="type">The type of the chain.</param>
    /// <returns><see langword="true"/> for an accepted coefficient.</returns>
    private static bool IsLinearCoefficient(ConstantExpression constant, Type type)
        => IsLinearConstant(constant, type) && !NumericValueEquals(constant.Value, 1) && !NumericValueEquals(constant.Value, -1);

    /// <summary>
    /// The parameters, constant coefficients and constant terms of a chain whose every term is a linear term
    /// (<see cref="IsLinearTerm"/>), recorded to check that the chain repeats nothing a rule could match: no parameter
    /// occurs twice, no coefficient value occurs twice, no coefficient equals a constant term, and the chain holds at most
    /// two constant terms. A mutable value: it lives in the walk's frame and is only used through that local.
    /// </summary>
    private struct LinearChainOperands
    {
        /// <summary>
        /// The parameters met as terms, factors or numerators (compared by reference, as a parameter has no other equality):
        /// each occurs once in the chain.
        /// </summary>
        private SmallOperandSet _parameters;

        /// <summary>
        /// The denominators of the linear quotients met: a denominator may divide several quotients, but is never a term, a
        /// factor or a numerator of the chain (§15).
        /// </summary>
        private SmallOperandSet _denominators;

        /// <summary>The values of the constant coefficients met (boxed primitives, compared by value).</summary>
        private SmallOperandSet _coefficients;

        /// <summary>The values of the constant terms met (boxed primitives, compared by value).</summary>
        private SmallOperandSet _constants;

        /// <summary>The number of constant terms met.</summary>
        private int _constantCount;

        /// <summary>The spine index of the node that holds the first constant term met.</summary>
        private int _firstConstantDepth;

        /// <summary>Whether a term was recorded.</summary>
        private bool _recorded;

        /// <summary>
        /// The number of constant terms the chain may hold: <c>2</c> for a linear chain (the default value of the field,
        /// <c>0</c>, stands for it), <c>1</c> for a grouped quotient chain (<see cref="ForGroupedChain"/>, §16).
        /// </summary>
        private int _constantLimit;

        /// <summary>Whether a linear quotient was recorded.</summary>
        private bool _quotient;

        /// <summary>Gets whether at least one term was recorded.</summary>
        public readonly bool HasOperands => _recorded;

        /// <summary>Gets whether at least one linear quotient was recorded.</summary>
        public readonly bool HasQuotients => _quotient;

        /// <summary>
        /// Creates the operands of a grouped quotient chain (<see cref="IsGroupedLinearQuotientChain"/>, §16): the checks of a
        /// linear chain, with at most one constant term.
        /// </summary>
        /// <returns>The empty operands.</returns>
        public static LinearChainOperands ForGroupedChain() => new() { _constantLimit = 1 };

        /// <summary>Records a linear term.</summary>
        /// <param name="term">A term accepted by <see cref="IsLinearTerm"/>.</param>
        /// <param name="depth">The spine index of the node that holds the term.</param>
        /// <param name="refusal">
        /// Receives, when the term repeats a parameter or a coefficient, makes a coefficient equal to a constant term, or is
        /// the third constant term of the chain, the cause, the spine index to report and the repeated key (see
        /// <see cref="ChainRefusal"/>); otherwise the default value.
        /// </param>
        /// <returns><see langword="true"/> when the term is accepted.</returns>
        public bool Add(Expression term, int depth, out ChainRefusal refusal)
        {
            _recorded = true;
            switch (term)
            {
                case ParameterExpression parameter:
                    return AddParameter(parameter, depth, out refusal);
                case ConstantExpression constant:
                    if (++_constantCount > (_constantLimit == 0 ? 2 : _constantLimit))
                    {
                        refusal = new ChainRefusal(FlattenRefusalCause.TooManyConstants, _firstConstantDepth, null);
                        return false;
                    }

                    if (_constantCount == 1) _firstConstantDepth = depth;

                    // Mission C3c (§21.3): values are compared by magnitude, as the global factoring compares coefficients.
                    object value = CoefficientMagnitude(constant.Value!);
                    _constants.Add(value);
                    return Accept(!_coefficients.Contains(value), FlattenRefusalCause.CoefficientEqualsConstant, depth, value, out refusal);
                case BinaryExpression { NodeType: ExpressionType.Divide } quotient:
                    _quotient = true;
                    return AddParameter((ParameterExpression)quotient.Left, depth, out refusal)
                        && AddDenominator((ParameterExpression)quotient.Right, depth, out refusal);
                default:
                    var product = (BinaryExpression)term;
                    return AddFactor(product.Left, depth, out refusal) && AddFactor(product.Right, depth, out refusal);
            }
        }

        /// <summary>Records the denominator of a linear quotient: a parameter that no term, factor or numerator holds.</summary>
        /// <param name="denominator">The denominator.</param>
        /// <param name="depth">The spine index of the node that holds the quotient.</param>
        /// <param name="refusal">Receives the refusal when the parameter was already met as a term, a factor or a numerator.</param>
        /// <returns><see langword="true"/> when the denominator is accepted (a repeated denominator is).</returns>
        private bool AddDenominator(ParameterExpression denominator, int depth, out ChainRefusal refusal)
        {
            if (!Accept(!_parameters.Contains(denominator), FlattenRefusalCause.RepeatedParameter, depth, denominator, out refusal)) return false;
            _denominators.Add(denominator);
            return true;
        }

        /// <summary>Records a factor of a product term: a parameter of the chain, or a constant coefficient.</summary>
        /// <param name="factor">A parameter or a constant.</param>
        /// <param name="depth">The spine index of the node that holds the product.</param>
        /// <param name="refusal">Receives the refusal when the parameter or the coefficient value was already met, or when the coefficient equals a constant term.</param>
        /// <returns><see langword="true"/> when the factor is accepted.</returns>
        private bool AddFactor(Expression factor, int depth, out ChainRefusal refusal)
        {
            if (factor is ParameterExpression parameter) return AddParameter(parameter, depth, out refusal);
            object value = CoefficientMagnitude(((ConstantExpression)factor).Value!);
            return Accept(_coefficients.Add(value), FlattenRefusalCause.RepeatedCoefficient, depth, value, out refusal)
                && Accept(!_constants.Contains(value), FlattenRefusalCause.CoefficientEqualsConstant, depth, value, out refusal);
        }

        /// <summary>Records a parameter, as a term, a factor or a numerator.</summary>
        /// <param name="parameter">The parameter.</param>
        /// <param name="depth">The spine index of the node that holds it.</param>
        /// <param name="refusal">Receives the refusal when the parameter was already met (a denominator included).</param>
        /// <returns><see langword="true"/> when the parameter is new.</returns>
        private bool AddParameter(ParameterExpression parameter, int depth, out ChainRefusal refusal)
            => Accept(!_denominators.Contains(parameter) && _parameters.Add(parameter), FlattenRefusalCause.RepeatedParameter, depth, parameter, out refusal);

        /// <summary>Builds the outcome of one check of a repetition.</summary>
        /// <param name="accepted">Whether the check passed.</param>
        /// <param name="cause">The cause reported when it did not.</param>
        /// <param name="depth">The spine index of the refusing node.</param>
        /// <param name="key">The repeated key.</param>
        /// <param name="refusal">Receives the refusal, or the default value.</param>
        /// <returns><paramref name="accepted"/>.</returns>
        private static bool Accept(bool accepted, FlattenRefusalCause cause, int depth, object key, out ChainRefusal refusal)
        {
            refusal = accepted ? default : new ChainRefusal(cause, depth, key);
            return accepted;
        }
    }

    /// <summary>
    /// A small set of operand keys (<see cref="LinearChainOperands"/>): the first four keys are kept inline, the others in a
    /// set created on first use, so that a chain refused within its first few terms allocates nothing. Keys are compared with
    /// <see cref="object.Equals(object?, object?)"/>, as the default comparer of the set does: by reference for a
    /// <see cref="ParameterExpression"/> (a framework class that does not override it), by value for a boxed primitive. A
    /// mutable value, used through its field only.
    /// </summary>
    private struct SmallOperandSet
    {
        /// <summary>The number of inline keys.</summary>
        private const int InlineCapacity = 4;

        /// <summary>The inline keys.</summary>
        private object? _key0, _key1, _key2, _key3;

        /// <summary>The number of inline keys in use.</summary>
        private int _count;

        /// <summary>The keys past the inline ones; <see langword="null"/> until needed.</summary>
        private HashSet<object>? _overflow;

        /// <summary>Adds <paramref name="key"/> unless it is already present.</summary>
        /// <param name="key">The key.</param>
        /// <returns><see langword="true"/> when the key was not present.</returns>
        public bool Add(object key)
        {
            if (InlineContains(key)) return false;
            switch (_count)
            {
                case 0: _key0 = key; break;
                case 1: _key1 = key; break;
                case 2: _key2 = key; break;
                case 3: _key3 = key; break;
                // One lookup of the overflow set, as the set of the historical walk did.
                default: return (_overflow ??= []).Add(key);
            }

            _count++;
            return true;
        }

        /// <summary>Determines whether <paramref name="key"/> is present.</summary>
        /// <param name="key">The key.</param>
        /// <returns><see langword="true"/> when the key is present.</returns>
        public readonly bool Contains(object key) => InlineContains(key) || (_overflow is not null && _overflow.Contains(key));

        /// <summary>Determines whether <paramref name="key"/> is one of the inline keys.</summary>
        /// <param name="key">The key.</param>
        /// <returns><see langword="true"/> when an inline key equals it.</returns>
        /// <remarks>
        /// A parameter is compared by reference without a call: <see cref="object.Equals(object?, object?)"/> would end in
        /// the virtual <see cref="object.Equals(object?)"/>, whose cost, for every term of a long chain, showed in the
        /// benchmarks. It is the same comparison, since <see cref="ParameterExpression"/> does not override it.
        /// </remarks>
        private readonly bool InlineContains(object key)
        {
            if (key is ParameterExpression)
            {
                return (_count > 0 && ReferenceEquals(_key0, key))
                    || (_count > 1 && ReferenceEquals(_key1, key))
                    || (_count > 2 && ReferenceEquals(_key2, key))
                    || (_count > 3 && ReferenceEquals(_key3, key));
            }

            return (_count > 0 && Equals(_key0, key))
                || (_count > 1 && Equals(_key1, key))
                || (_count > 2 && Equals(_key2, key))
                || (_count > 3 && Equals(_key3, key));
        }
    }
}