using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;

namespace Utils.Expressions;

/// <summary>
/// The declarative preselection of the signature rules of a flatten group for pairs of distant operands (mission FLATTEN-MULT-GROUPS,
/// <c>docs/expressions/FlattenArchitecture.md</c>, "Pair rules"). Generic: the engine reads the declarations of the plan (the rule
/// buckets of the operators of a group, the types and the signature attributes of their parameters) and never an algebraic meaning.
/// </summary>
/// <remarks>
/// <para>
/// <b>Classification of the rules.</b> For each binary operator a group declares, every rule of the plan's bucket of that operator is
/// one of three kinds, computed once per plan:
/// </para>
/// <list type="bullet">
/// <item><description><b>Selective</b>: a positional rule <c>(node, left, right)</c> whose two operand parameters are each narrowed by a
/// framework node class or a signature attribute of a type shipped with the engine. Whether an operand can fill one of its slots is
/// decided by the very parameter check of the dispatch (<see cref="CheckParameter"/>), without invoking the rule: such a rule is offered
/// only the pairs of operands that fit both of its slots.</description></item>
/// <item><description><b>Generic</b>: a rule with at least one operand parameter of type <see cref="Expression"/> without any attribute.
/// Every operand fits that slot, so a preselection cannot narrow its pairs: it is never offered by this mechanism, and a consumer that
/// uses it must cover the role of such rules by its own treatment (the simplifier's normal form, which a test of its plan pins).</description></item>
/// <item><description><b>Unselectable</b>: any other shape (a custom signature attribute, which may run user code and is never called to
/// build an index, ETC A-10; a method-level signature of an unknown attribute type; another invocation shape). A group holding one is
/// not complete (<see cref="FlattenPairRules.IsComplete"/>) and its consumer keeps the historical treatment.</description></item>
/// </list>
/// <para>
/// <b>Invocation.</b> A preselected pair is dispatched by <see cref="TryApplyFlattenPairRules"/> through the shared dispatch of the
/// signature rules (<see cref="DispatchWithinOperation"/>): the same signature matching, admission, effect gate, invocation, exception
/// contract, budgets and tracing as a node of the traversal, over the preselected subset of the bucket, in plan order. The preselection
/// only removes candidates whose parameter checks fail; the rules still validate the pair themselves.
/// </para>
/// </remarks>
public abstract partial class ExpressionTransformer
{
    /// <summary>The largest number of selective rules per operator: their fits are bit masks of a <see cref="ulong"/>.</summary>
    internal const int FlattenPairMaxRulesPerOperator = 64;

    /// <summary>
    /// The preselection of the signature rules of one flatten group for pairs of operands (see the remarks of this file): a description
    /// of the group's classification, immutable, built once per plan and group and shared by every instance of the transformer type. The
    /// rules themselves stay in the plan; <see cref="FlattenPairFit"/> and <see cref="TryApplyFlattenPairRules"/> read them.
    /// </summary>
    internal sealed class FlattenPairRules
    {
        /// <summary>Initializes the description of a group's preselection.</summary>
        /// <param name="direct">The direct operator of the group.</param>
        /// <param name="inverse">Its inverse operator.</param>
        /// <param name="selectiveDirect">The methods of the selective rules of the direct operator, in plan order.</param>
        /// <param name="selectiveInverse">The methods of the selective rules of the inverse operator, in plan order.</param>
        /// <param name="generic">The methods of the generic rules of both operators, in plan order.</param>
        /// <param name="complete">Whether no rule of the two buckets is unselectable.</param>
        internal FlattenPairRules(ExpressionType direct, ExpressionType inverse, MethodInfo[] selectiveDirect, MethodInfo[] selectiveInverse, MethodInfo[] generic, bool complete)
        {
            Direct = direct;
            Inverse = inverse;
            SelectiveDirect = selectiveDirect;
            SelectiveInverse = selectiveInverse;
            GenericRules = generic;
            IsComplete = complete;
        }

        /// <summary>Gets the direct operator of the group.</summary>
        internal ExpressionType Direct { get; }

        /// <summary>Gets the inverse operator of the group.</summary>
        internal ExpressionType Inverse { get; }

        /// <summary>
        /// Gets whether every rule of the buckets of the group's binary operators is selective or generic: a consumer relies on the
        /// preselection only when it is complete.
        /// </summary>
        internal bool IsComplete { get; }

        /// <summary>Gets whether a selective rule exists at all (otherwise no pair can be offered).</summary>
        internal bool HasSelectiveRules => SelectiveDirect.Length + SelectiveInverse.Length > 0;

        /// <summary>Gets the methods of the selective rules of the direct operator, in plan order.</summary>
        internal MethodInfo[] SelectiveDirect { get; }

        /// <summary>Gets the methods of the selective rules of the inverse operator, in plan order.</summary>
        internal MethodInfo[] SelectiveInverse { get; }

        /// <summary>Gets the methods of the generic rules of both operators, in plan order (for inventories and tests).</summary>
        internal MethodInfo[] GenericRules { get; }
    }

    /// <summary>
    /// The selective rules of <paramref name="operation"/> whose <paramref name="slot"/> operand parameter accepts
    /// <paramref name="operand"/>, as a bit mask over the selective rules of that operator: the parameter check of the dispatch
    /// (<see cref="CheckParameter"/>), the rules never invoked. One structural visit per rule examined.
    /// </summary>
    /// <param name="pairRules">The preselection of the group.</param>
    /// <param name="operand">A prepared operand.</param>
    /// <param name="operation">The direct or the inverse operator of the group.</param>
    /// <param name="slot">0 for the left operand, 1 for the right one.</param>
    /// <returns>The mask (bit <c>i</c> for the <c>i</c>-th selective rule).</returns>
    /// <remarks>Only attributes of the types shipped with the engine are matched (no user code); an extension node fits no narrowed
    /// slot and its virtual properties are never read (ETC R4).</remarks>
    internal ulong FlattenPairFit(FlattenPairRules pairRules, Expression operand, ExpressionType operation, int slot)
    {
        TransformRule[] rules = SelectiveRulesOf(pairRules, operation);
        ulong mask = 0;
        for (int i = 0; i < rules.Length; i++)
        {
            ExpressionResourceBudget.ConsumeStructuralVisit();
            if (CheckParameter(operand, rules[i].Parameters[1 + slot])) mask |= 1UL << i;
        }

        return mask;
    }

    /// <summary>The selective rules of <paramref name="operation"/> in the group <paramref name="pairRules"/> describes.</summary>
    /// <param name="pairRules">The preselection of a group of this transformer's plan.</param>
    /// <param name="operation">The direct or the inverse operator of the group.</param>
    /// <returns>The rules, in plan order.</returns>
    /// <exception cref="ArgumentException"><paramref name="operation"/> is not a binary operator of the group.</exception>
    private TransformRule[] SelectiveRulesOf(FlattenPairRules pairRules, ExpressionType operation)
    {
        if (_transformPlan.GetFlattenOperator(pairRules.Direct)?.Group is not FlattenGroup group || !ReferenceEquals(group.PairRules, pairRules))
        {
            throw new ArgumentException("The preselection does not belong to this transformer's plan.", nameof(pairRules));
        }

        if (operation == pairRules.Direct) return group.PairDirectRules;
        if (operation == pairRules.Inverse) return group.PairInverseRules;
        throw new ArgumentException("The operation is not a binary operator of the group.", nameof(operation));
    }

    /// <summary>
    /// Gets the pair preselection of the flatten group whose chains <paramref name="root"/> roots (see <see cref="FlattenPairRules"/>),
    /// built once per plan and group.
    /// </summary>
    /// <param name="root">The root of a chain of this transformer's plan.</param>
    /// <returns>The preselection, or <see langword="null"/> when the node roots no chain or its group has no binary inverse.</returns>
    internal FlattenPairRules? FlattenPairRulesOf(Expression root)
        => FlattenGroupOf(root, out _) is FlattenGroup group ? group.EnsurePairRules(_transformPlan) : null;

    /// <summary>
    /// Classifies the rules of the bucket of a group's binary operator (see the remarks of this file).
    /// </summary>
    /// <param name="bucket">The plan's bucket of the operator.</param>
    /// <param name="selective">Receives the selective rules, in plan order.</param>
    /// <param name="generic">Receives the generic rules, in plan order.</param>
    /// <returns><see langword="true"/> when no rule is unselectable and at most <see cref="FlattenPairMaxRulesPerOperator"/> are selective.</returns>
    private static bool ClassifyPairRules(TransformRule[] bucket, List<TransformRule> selective, List<MethodInfo> generic)
    {
        bool complete = true;
        foreach (TransformRule rule in bucket)
        {
            TransformParameter[] parameters = rule.Parameters;
            bool positionalPair = rule.Kind == InvocationKind.Positional && parameters.Length == 3
                && rule.Signature is not null && IsKnownSignatureAttributeType(rule.Signature.GetType())
                && parameters[0].ParameterType.IsAssignableFrom(typeof(BinaryExpression));
            if (!positionalPair || parameters[1].UncachedSignatureParameter is not null || parameters[2].UncachedSignatureParameter is not null)
            {
                complete = false;
                continue;
            }

            if (IsUnconstrained(parameters[1]) || IsUnconstrained(parameters[2]))
            {
                generic.Add(rule.Method);
                continue;
            }

            selective.Add(rule);
        }

        return complete && selective.Count <= FlattenPairMaxRulesPerOperator;
    }

    /// <summary>Whether a parameter accepts every operand: of type <see cref="Expression"/> (or a base of it) without a signature.</summary>
    /// <param name="parameter">An operand parameter.</param>
    /// <returns><see langword="true"/> for an unconstrained parameter.</returns>
    private static bool IsUnconstrained(TransformParameter parameter)
        => parameter.Signature is null && parameter.ParameterType.IsAssignableFrom(typeof(Expression));

    /// <summary>
    /// Applies to the pair (<paramref name="left"/>, <paramref name="right"/>) the selective rules of <paramref name="operation"/> whose
    /// bits are set in <paramref name="rules"/>: the node <c>left op right</c> is built and handed to the shared dispatch over that subset
    /// (<see cref="DispatchWithinOperation"/>: one transformation visit, the effect gate, the rules in plan order, tracing). Nothing is
    /// prepared or finalized; the first rule that produces a result decides.
    /// </summary>
    /// <param name="pairRules">The preselection of the group.</param>
    /// <param name="operation">The direct or the inverse operator of the group.</param>
    /// <param name="left">The prepared left operand.</param>
    /// <param name="right">The prepared right operand.</param>
    /// <param name="rules">The preselected rules (a mask over the selective rules of <paramref name="operation"/>, as
    /// <see cref="FlattenPairFit"/> computes it); an empty mask applies nothing.</param>
    /// <param name="result">The result of the rule that applied.</param>
    /// <returns><see langword="true"/> when a rule produced <paramref name="result"/>.</returns>
    /// <exception cref="InvalidOperationException">No operation of this transformer runs.</exception>
    internal bool TryApplyFlattenPairRules(FlattenPairRules pairRules, ExpressionType operation, Expression left, Expression right, ulong rules, out Expression? result)
    {
        result = null;
        if (rules == 0) return false;
        if (!ExpressionResourceBudget.IsActive) throw new InvalidOperationException("Pair rules are applied inside an operation only.");

        TransformRule[] all = SelectiveRulesOf(pairRules, operation);
        var candidates = new TransformRule[System.Numerics.BitOperations.PopCount(rules)];
        int count = 0;
        for (int i = 0; i < all.Length; i++)
        {
            if ((rules & (1UL << i)) != 0) candidates[count++] = all[i];
        }

        BinaryExpression node = Expression.MakeBinary(operation, left, right);
        return DispatchWithinOperation(node, candidates, out result) && result is not null;
    }

    /// <summary>The lazily built pair preselection of a flatten group (see <see cref="FlattenGroup.EnsurePairRules"/>).</summary>
    private sealed partial class FlattenGroup
    {
        /// <summary>The preselection, built on first use (published last, after the rule arrays).</summary>
        private FlattenPairRules? _pairRules;

        /// <summary>Gets the selective rules of the direct operator (set before <see cref="PairRules"/> is published).</summary>
        public TransformRule[] PairDirectRules { get; private set; } = [];

        /// <summary>Gets the selective rules of the inverse operator (set before <see cref="PairRules"/> is published).</summary>
        public TransformRule[] PairInverseRules { get; private set; } = [];

        /// <summary>Gets the published preselection, or <see langword="null"/> before <see cref="EnsurePairRules"/>.</summary>
        public FlattenPairRules? PairRules => Volatile.Read(ref _pairRules);

        /// <summary>Gets the pair preselection of this group, built once from the plan's buckets.</summary>
        /// <param name="plan">The plan that owns the group.</param>
        /// <returns>The preselection, or <see langword="null"/> when the group has no binary inverse operator.</returns>
        /// <remarks>A benign race builds equal arrays twice; the lock keeps the arrays and the description of one build together.</remarks>
        public FlattenPairRules? EnsurePairRules(TransformPlan plan)
        {
            if (Volatile.Read(ref _pairRules) is { } existing) return existing;
            if (Inverse is not ExpressionType inverse) return null;
            lock (this)
            {
                if (_pairRules is { } built) return built;
                var direct = new List<TransformRule>();
                var inverted = new List<TransformRule>();
                var generic = new List<MethodInfo>();
                bool complete = ClassifyPairRules(plan.GetCandidates(Direct), direct, generic);
                complete &= ClassifyPairRules(plan.GetCandidates(inverse), inverted, generic);
                PairDirectRules = [.. direct];
                PairInverseRules = [.. inverted];
                var created = new FlattenPairRules(Direct, inverse, MethodsOf(PairDirectRules), MethodsOf(PairInverseRules), [.. generic], complete);
                Volatile.Write(ref _pairRules, created);
                return created;
            }
        }

        /// <summary>The methods of <paramref name="rules"/>.</summary>
        /// <param name="rules">Rules.</param>
        /// <returns>Their methods, in order.</returns>
        private static MethodInfo[] MethodsOf(TransformRule[] rules)
        {
            var methods = new MethodInfo[rules.Length];
            for (int i = 0; i < rules.Length; i++) methods[i] = rules[i].Method;
            return methods;
        }
    }
}
