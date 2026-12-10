using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// Mission FLATTEN-MULT-GLOBAL (see <c>docs/expressions/SimplifierFlatten.md</c> §37): the global normalization of the multiplicative
/// chains of <see cref="ExpressionSimplifier"/>. A chain of ordinary <see cref="double"/> products and quotients whose leaves are
/// parameters and finite non-zero constants, possibly under negations and integer powers, is extracted by the declarative Flatten
/// engine, every power is propagated to the factors of its base, the occurrences of each parameter are merged into one exponent
/// whatever their position, and the chain is rebuilt once, as a product of powers or a quotient of two such products.
/// </summary>
public partial class ExpressionSimplifier
{
    /// <summary>
    /// The largest number of leaf occurrences (parameters and constants, every occurrence of a shared node counted) of a chain the
    /// multiplicative admission accepts; a larger chain keeps the level by level treatment.
    /// </summary>
    internal const int MultiplicativeChainMaxLeaves = 1024;

    /// <summary>
    /// The largest magnitude of an exponent the multiplicative normalization handles: a power of a larger integer exponent, a
    /// propagated exponent or a merged exponent beyond it refuses the chain (or declines its normalization), so every exponent is
    /// an integer that a <see cref="double"/> represents exactly and every sum or product of exponents is exact (the rounding of
    /// <c>1 + 1E+300</c>, gen#345 of §36.4, cannot happen).
    /// </summary>
    internal const long MultiplicativeMaxExponent = 1L << 53;

    /// <summary>
    /// The largest number of leaf occurrences of a multiplicative chain admitted inside a refused multiplicative chain (a crossed
    /// operand, or a product a level of the refused chain rebuilt): such a chain is an inner node whose boundary is finished anyway,
    /// so only small inner chains are walked and normalized at their level (§37.12).
    /// </summary>
    internal const int MultiplicativeInnerChainMaxLeaves = 64;

    /// <summary>Backing field of <see cref="MultiplicativeFlattenDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_multiplicativeFlattenDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the multiplicative normalization of mission FLATTEN-MULT-GLOBAL is off: the admission
    /// refuses every multiplicative chain before any walk and the power rule declines, so the products, quotients and powers are
    /// simplified level by level as on <c>master</c> <c>4c16f2ba</c>. Audits and tests only (harness <c>S5_REFERENCE_SWITCH</c>);
    /// <see langword="false"/> by default.
    /// </summary>
    internal static bool MultiplicativeFlattenDisabled
    {
        get => t_multiplicativeFlattenDisabled;
        set => t_multiplicativeFlattenDisabled = value;
    }

    /// <summary>Backing field of <see cref="MultiplicativeCancellationDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_multiplicativeCancellationDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the multiplicative normalization keeps the direct and the inverted occurrences of a
    /// parameter apart instead of cancelling them (§37.9): <c>(a * b) / (c * a)</c> then gives <c>(a * b) / (a * c)</c> instead of
    /// <c>b / c</c>, and <c>(a ** 3) / a</c> stays as it is. The merges of occurrences of one orientation are kept. The cancellation
    /// is the identity <c>x ** m * x ** -n = x ** (m - n)</c> with <c>x ** 0 = 1</c> (the identities of the "Symbolic-equivalence
    /// contract" the binary rules already apply to <c>x * x ** -1</c>), valid for a non-zero finite <c>x</c>; this switch is the
    /// owner's choice between the two contracts. Audits and tests only; <see langword="false"/> (cancellation on) by default.
    /// </summary>
    internal static bool MultiplicativeCancellationDisabled
    {
        get => t_multiplicativeCancellationDisabled;
        set => t_multiplicativeCancellationDisabled = value;
    }

    /// <summary>Backing field of <see cref="PowerFactoringDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_powerFactoringDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the global factoring keeps an integer power of a parameter as an atomic factor (the
    /// engine before mission FLATTEN-MULT-GLOBAL, I3): <c>a ** 3 + a ** 2</c> then has no common factor. By default the power is a
    /// multiplicity of its base, so <c>a ** 3 + a ** 2</c> gives <c>(a ** 2) * (1 + a)</c> (§37.10). Audits and tests only;
    /// <see langword="false"/> by default.
    /// </summary>
    internal static bool PowerFactoringDisabled
    {
        get => t_powerFactoringDisabled;
        set => t_powerFactoringDisabled = value;
    }

    /// <summary>
    /// Whether the factoring indexes <paramref name="factor"/> under its base (mission FLATTEN-MULT-GLOBAL, I3): an ordinary
    /// <see cref="double"/> power of a parameter by an integer constant of at least <c>2</c> (and at most
    /// <see cref="MultiplicativeMaxExponent"/>), the factors of the normal form. By type tests and boxed values only.
    /// </summary>
    /// <param name="factor">A factor of a monomial.</param>
    /// <param name="parameter">Receives its base.</param>
    /// <param name="exponent">Receives its exponent.</param>
    /// <returns><see langword="true"/> for such a power, while <see cref="PowerFactoringDisabled"/> is off.</returns>
    private static bool TryGetIndexedPower(Expression factor, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ParameterExpression? parameter, out long exponent)
    {
        parameter = null;
        exponent = 0;
        if (t_powerFactoringDisabled
            || factor is not BinaryExpression { NodeType: ExpressionType.Power, Left: ParameterExpression powered, Right: ConstantExpression constant } power
            || !ReferenceEquals(power.Type, typeof(double))
            || !IsOrdinaryBinaryArithmetic(power)
            || !TryGetIntegerExponent(constant, out long value)
            || value < 2)
        {
            return false;
        }

        parameter = powered;
        exponent = value;
        return true;
    }

    /// <summary>
    /// Whether the monomial <paramref name="term"/> holds an integer power of a parameter the factoring indexes under its base
    /// (<see cref="TryGetIndexedPower"/>): the power itself, or a factor of an ordinary product, its right spine walked up to
    /// <see cref="EqualBaseMergeMaxFactors"/> factors (a canonical product is right-associated).
    /// </summary>
    /// <param name="term">A prepared monomial.</param>
    /// <returns><see langword="true"/> when it holds such a power.</returns>
    private static bool HoldsIndexedPower(Expression term)
    {
        Expression current = term;
        for (int factors = 0; factors < EqualBaseMergeMaxFactors; factors++)
        {
            if (current is BinaryExpression { NodeType: ExpressionType.Multiply } product && IsOrdinaryBinaryArithmetic(product))
            {
                if (TryGetIndexedPower(product.Left, out _, out _)) return true;
                current = product.Right;
                continue;
            }

            return TryGetIndexedPower(current, out _, out _);
        }

        return false;
    }

    /// <summary>The factor <c>parameter ** exponent</c> of a normal form: the parameter itself for <c>1</c>.</summary>
    /// <param name="parameter">The parameter.</param>
    /// <param name="exponent">A positive exponent.</param>
    /// <returns>The factor.</returns>
    private static Expression PowerOfParameter(ParameterExpression parameter, long exponent)
        => exponent == 1 ? parameter : Expression.Power(parameter, Expression.Constant((double)exponent));

    /// <summary>
    /// Normalizes a whole multiplicative chain admitted by <see cref="MultiplicativeFlattenAdmission"/>: its terms, extracted by the
    /// Flatten engine with their orientation (<see cref="ExpressionType.Multiply"/> for a direct factor, <see cref="ExpressionType.Divide"/>
    /// for an inverted one, the double inversions resolved by the engine), are analyzed into one exponent per parameter, a sign and two
    /// constant coefficients (<see cref="MultiplicativeNormalForm"/>), then rebuilt once (<see cref="BuildMultiplicativeNormalForm"/>).
    /// </summary>
    /// <param name="source">The raw root of the chain: an ordinary <see cref="double"/> <c>Multiply</c> or <c>Divide</c> node.</param>
    /// <param name="terms">The raw oriented terms of the chain, in source order.</param>
    /// <returns>The normalized chain, or <see langword="null"/> when a constant folds out of the finite non-zero range (the chain is then
    /// simplified level by level, as a declined chain: its sub-chains are not extracted again).</returns>
    /// <remarks>
    /// <para>
    /// <b>No preparation.</b> Every leaf of an admitted chain is a parameter or a finite non-zero <see cref="double"/> constant, which
    /// the transformation would return unchanged, and every inner node an ordinary operator the analysis reads itself: nothing is
    /// prepared, so no intermediate product, quotient or distributed power is ever built and transformed again (§37.4). A term that is
    /// a power of a product (<c>(a * b) ** 3</c>) or a negation is analyzed in place, its exponent propagated to the factors of its
    /// base; the chain of such a base is extracted by the same engine (<see cref="ExpressionTransformer.TryExtractFlattenedChain"/>),
    /// so its inversions are those of the declaration as well.
    /// </para>
    /// <para>
    /// <b>Evaluations and user code.</b> The leaves are parameters and boxed <see cref="double"/> constants: their evaluation is inert,
    /// so merging two occurrences of a parameter or dropping a cancelled one is allowed under every <see cref="Options"/>, and no user
    /// code (no <see cref="object.Equals(object?)"/>, no conversion, no member of an extension node) runs: parameters are grouped by
    /// reference (never by name), constants by their boxed value.
    /// </para>
    /// <para>
    /// <b>Derived simplifiers.</b> The rule is <see langword="private"/>: the plan of a derived simplifier holds no multiplicative
    /// group, so its products and quotients keep the level by level treatment, with its own rules.
    /// </para>
    /// </remarks>
    [Flatten(ExpressionType.Multiply, ExpressionType.Divide)]
    private Expression? FlattenMultiplicativeChain(Expression source, FlattenedTerm[] terms)
    {
        var form = new MultiplicativeNormalForm();
        foreach (FlattenedTerm term in terms)
        {
            if (!AccumulateMultiplicativeFactor(term.Operand, term.Operation == ExpressionType.Divide ? -1 : 1, form)) return DeclineMultiplicativeChain();
        }

        return BuildMultiplicativeNormalForm(form) ?? DeclineMultiplicativeChain();
    }

    /// <summary>
    /// The boundary finishing of a refused multiplicative chain (§37.11): when the level by level result of the chain is an admissible
    /// tree with global work, which the raw admission could not see (<c>(y - 0) / y</c> is refused for its difference, its levels give
    /// <c>y / y</c>; <c>(z * (2 + 1)) / (z * (2 + 1))</c> gives <c>(3 * z) / (3 * z)</c>), it is normalized at once, as the next
    /// call's admission normalized it.
    /// </summary>
    /// <param name="root">The raw root of the refused chain (any node: only a multiplicative root is finished).</param>
    /// <param name="result">Its level by level result.</param>
    /// <returns>The normalized result, or <paramref name="result"/>.</returns>
    /// <remarks>
    /// The result is the end of the levels: its leaves are prepared, so nothing is prepared again; the walk is the admission's own
    /// (<see cref="WalkMultiplicativeTree"/>, no refusal recorded: the result is not a node of the source), the normalization the rule's.
    /// Only at the boundary of the chain (<see cref="ExpressionTransformer.FinishRefusedChain"/>), never on an inner node, whose result
    /// an enclosing level collects again.
    /// </remarks>
    private Expression FinishRefusedMultiplicativeChain(Expression root, Expression result)
    {
        if (t_multiplicativeFlattenDisabled || root is not BinaryExpression { NodeType: ExpressionType.Multiply or ExpressionType.Divide }) return result;
        if (!IsCompositeMultiplicativeFactor(result) || WalkMultiplicativeTree(result, 1, null, null, allowAtomic: true, MultiplicativeChainMaxLeaves) != MultiplicativeWalk.Admitted) return result;

        var form = new MultiplicativeNormalForm();
        if (!AccumulateMultiplicativeFactor(result, 1, form) || !HasDistinctAtomics(form)) return result;
        return BuildMultiplicativeNormalForm(form) ?? result;
    }

    /// <summary>
    /// Whether the atomic factors of <paramref name="form"/> have pairwise different canonical keys: atomic factors are never compared
    /// nor merged (no comparer call, so no user code), so two of them that may be equal would be left side by side for the binary rule
    /// of the next call to merge; such a tree is kept as the levels built it. Keys are structural (S4) and are computed only when two
    /// atomic factors at least are present.
    /// </summary>
    /// <param name="form">The analyzed tree.</param>
    /// <returns><see langword="true"/> when no two atomic factors share a key.</returns>
    private bool HasDistinctAtomics(MultiplicativeNormalForm form)
    {
        if (form.Atomics.Count < 2) return true;
        ParameterExpression[][] scopes = CaptureLexicalScopeSnapshot();
        var keys = new List<ExpressionCanonicalOrder.KeyNode>(form.Atomics.Count);
        foreach ((Expression atomic, _) in form.Atomics) keys.Add(GetCanonicalKey(atomic, scopes, record: false));
        keys.Sort(static (x, y) => x.CompareTo(y));
        for (int i = 1; i < keys.Count; i++)
        {
            if (keys[i - 1].CompareTo(keys[i]) == 0) return false;
        }

        return true;
    }

    /// <summary>Counts a declined multiplicative normalization and returns <see langword="null"/>.</summary>
    /// <returns><see langword="null"/>.</returns>
    private static Expression? DeclineMultiplicativeChain()
    {
        if (t_admissionStatistics is { } statistics) statistics.MultiplicativeDeclined++;
        return null;
    }

    /// <summary>
    /// Distributes an integer power over a product, a quotient, a power or a negation of admissible factors when the power is not
    /// a term of an admitted multiplicative chain (a power at the root, under a sum, an argument): <c>(a * b) ** 2</c> gives
    /// <c>(a ** 2) * (b ** 2)</c>, <c>((a / b) ** 2) ** 3</c> gives <c>(a ** 6) / (b ** 6)</c>, <c>(-a) ** 3</c> gives <c>-(a ** 3)</c>,
    /// with the analysis and the reconstruction of <see cref="FlattenMultiplicativeChain"/>.
    /// </summary>
    /// <param name="e">The power node, its operands prepared.</param>
    /// <param name="left">The prepared base.</param>
    /// <param name="right">The constant exponent.</param>
    /// <returns>The distributed form, or <see langword="null"/> when the rule does not apply.</returns>
    /// <remarks>
    /// Only an integer exponent of at least <c>2</c>: <c>0</c>, <c>1</c> and the negative exponents are rewritten first by
    /// <see cref="PowerByZeroOrOne"/> (a negative one into the reciprocal of the positive power, which this rule then distributes).
    /// A fractional exponent is never distributed: <c>((-2) * (-8)) ** 0.5</c> is <c>4</c>, <c>((-2) ** 0.5) * ((-8) ** 0.5)</c>
    /// is <c>NaN</c> (§37.6). The base must be admissible as a chain is (<see cref="IsAdmissibleMultiplicativeTree"/>), and composite:
    /// a power of a parameter is already a factor of the normal form. It is the only orientation of the identity: no rule rebuilds a
    /// power of a product from a product of powers (§37.8), and <see cref="MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)"/>,
    /// which builds <c>(a * b) ** 2</c> from <c>(a * b) * (a * b)</c> in a refused chain, transforms its power, so this rule distributes it.
    /// </remarks>
    [ExpressionSignature(ExpressionType.Power)]
    private Expression? PowerOfMultiplicativeChain(BinaryExpression e, Expression left, ConstantExpression right)
    {
        if (t_multiplicativeFlattenDisabled || !IsOrdinaryBinaryArithmetic(e) || !ReferenceEquals(e.Type, typeof(double))) return null;
        if (!TryGetIntegerExponent(right, out long exponent) || exponent < 2) return null;
        if (!IsCompositeMultiplicativeFactor(left) || !IsAdmissibleMultiplicativeTree(left, exponent)) return null;

        var form = new MultiplicativeNormalForm();
        if (!AccumulateMultiplicativeFactor(left, exponent, form) || !HasDistinctAtomics(form)) return null;
        if (t_admissionStatistics is { } statistics) statistics.MultiplicativeDistributions++;
        return BuildMultiplicativeNormalForm(form);
    }

    /// <summary>
    /// The multiplicative part of <see cref="FlattenAdmission"/>: admits the chain rooted at <paramref name="root"/> when it is a chain
    /// of ordinary <see cref="double"/> operators over admissible factors (<see cref="IsAdmissibleMultiplicativeTree"/>).
    /// </summary>
    /// <param name="root">The raw root of a multiplicative chain.</param>
    /// <returns><see cref="ExpressionRuleRejection.None"/> for an admitted chain, otherwise <see cref="ExpressionRuleRejection.ChainNotAdmitted"/>.</returns>
    /// <remarks>
    /// <para>
    /// <b>Before any preparation.</b> The decision is made on the raw tree, by type tests and framework properties only (an extension
    /// node is never read), with one structural visit per node; nothing is prepared, compared or evaluated.
    /// </para>
    /// <para>
    /// <b>Known refusals.</b> A refused chain is transformed level by level, and each multiplicative node below its root is offered
    /// in turn as the root of a chain of its own. Every local cause of a refusal (a leaf that is not admissible, an operator that is
    /// not ordinary, a power whose exponent is not an admissible integer) is inherited by every multiplicative node that contains it,
    /// so the walk records, in the operation's table (<see cref="ExpressionResourceBudget.Session.FlattenMultiplicativeRefusals"/>),
    /// the multiplicative nodes of the path from the root to the cause; such a node, offered later, is refused by one lookup instead
    /// of a walk, so the admission of a refused chain stays linear in its size. A chain refused for its size records the nodes of the
    /// path proven to hold more than <see cref="MultiplicativeChainMaxLeaves"/> leaves; a refusal by the magnitude of a propagated
    /// exponent depends on the powers above a node, so it records nothing.
    /// </para>
    /// </remarks>
    private ExpressionRuleRejection MultiplicativeFlattenAdmission(BinaryExpression root)
    {
        if (t_multiplicativeFlattenDisabled || !ReferenceEquals(root.Type, typeof(double))) return ExpressionRuleRejection.ChainNotAdmitted;

        FlattenAdmissionStatistics? statistics = t_admissionStatistics;
        if (statistics is not null) statistics.MultiplicativeAdmissions++;

        // A node inside a refused multiplicative chain (a crossed operand, or a product a level rebuilt) is an inner node of that chain,
        // whose boundary is finished once the levels are done (FinishRefusedMultiplicativeChain). Walking every product the levels
        // rebuild in full would cost the size of the chain per level (quadratic, §37.12): such a node is only admitted up to
        // MultiplicativeInnerChainMaxLeaves leaves, so a small inner chain ((-y) / (-y)) is still normalized at its level.
        int maxLeaves = RefusedChainState is null ? MultiplicativeChainMaxLeaves : MultiplicativeInnerChainMaxLeaves;

        ExpressionResourceBudget.Session? session = ExpressionResourceBudget.ActiveSession;
        if (session?.FlattenMultiplicativeRefusals is { } refusals && refusals.Contains(root))
        {
            // The lookup replaces a walk of at least one node: it is counted as one.
            ExpressionResourceBudget.ConsumeStructuralVisit();
            if (statistics is not null) statistics.MultiplicativeKnownRefusals++;
            return ExpressionRuleRejection.ChainNotAdmitted;
        }

        if (WalkMultiplicativeTree(root, 1, session, statistics, allowAtomic: false, maxLeaves) == MultiplicativeWalk.Admitted)
        {
            if (statistics is not null) statistics.MultiplicativeAccepted++;
            return ExpressionRuleRejection.None;
        }

        if (statistics is not null) statistics.MultiplicativeRefused++;
        return ExpressionRuleRejection.ChainNotAdmitted;
    }

    /// <summary>The outcome of <see cref="WalkMultiplicativeTree"/>.</summary>
    private enum MultiplicativeWalk
    {
        /// <summary>The tree is admissible and its normal form does global work.</summary>
        Admitted,

        /// <summary>
        /// The tree is admissible but its normal form does no global work: no parameter occurs twice and no power has to be
        /// distributed or inverted, so the level by level treatment keeps it (§37.3).
        /// </summary>
        NoGlobalWork,

        /// <summary>The tree is not admissible.</summary>
        Refused,
    }

    /// <summary>
    /// Whether <paramref name="tree"/>, raised to <paramref name="exponent"/>, is admissible for the multiplicative normalization (see
    /// <see cref="WalkMultiplicativeTree"/>), without recording any refusal: the test of the power rule on a prepared base.
    /// </summary>
    /// <param name="tree">A raw or prepared factor tree.</param>
    /// <param name="exponent">The exponent the tree is raised to (its magnitude is propagated).</param>
    /// <returns><see langword="true"/> when the tree is admissible.</returns>
    private bool IsAdmissibleMultiplicativeTree(Expression tree, long exponent) => WalkMultiplicativeTree(tree, exponent, null, null, allowAtomic: true, MultiplicativeChainMaxLeaves) != MultiplicativeWalk.Refused;

    /// <summary>
    /// Walks a factor tree and tells whether it is admissible for the multiplicative normalization: every inner node an ordinary
    /// <see cref="double"/> product or quotient the Flatten engine crosses, an ordinary negation, or an ordinary power whose exponent
    /// is an integer constant of magnitude at most <see cref="MultiplicativeMaxExponent"/>; every leaf a <see cref="double"/> parameter
    /// or a finite non-zero <see cref="double"/> constant; at most <see cref="MultiplicativeChainMaxLeaves"/> leaf occurrences; every
    /// propagated exponent of magnitude at most <see cref="MultiplicativeMaxExponent"/>.
    /// </summary>
    /// <param name="tree">The root of the tree.</param>
    /// <param name="exponent">The exponent the tree is raised to.</param>
    /// <param name="session">The session whose table receives the known refusals, or <see langword="null"/> to record nothing.</param>
    /// <param name="statistics">The opt-in counters of the thread, or <see langword="null"/>.</param>
    /// <param name="allowAtomic">
    /// Whether inert factors of another shape are kept as atomic factors (a prepared tree, B4); <see langword="false"/> for the raw
    /// admission, which refuses them.
    /// </param>
    /// <param name="maxLeaves">
    /// The leaf bound of the walk: <see cref="MultiplicativeChainMaxLeaves"/>, or <see cref="MultiplicativeInnerChainMaxLeaves"/> for an
    /// inner node of a refused chain (a size refusal under that reduced bound records nothing).
    /// </param>
    /// <returns>
    /// <see cref="MultiplicativeWalk.Admitted"/> when the tree is admissible and its normal form does global work (a parameter
    /// occurs twice, or a power has a composite base or an exponent other than an integer of at least <c>2</c>);
    /// <see cref="MultiplicativeWalk.NoGlobalWork"/> when it is admissible without such work; otherwise
    /// <see cref="MultiplicativeWalk.Refused"/>.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Iterative, one structural visit per node examined, every occurrence of a shared node walked (bounded by the leaf limit). The
    /// orientation of a factor plays no part in its admissibility, so the walk descends both operands of a quotient alike: the
    /// inversions are read only from the engine's extraction, by the analysis.
    /// </para>
    /// <para>
    /// <b>No global work.</b> A chain without repetition and without a power to distribute keeps its level by level treatment: its
    /// factors are those of the historical canonical product, and the association of its quotients stays the one of the source
    /// (an open decision of the owner since §36.10, which this mission keeps). The property holds for every multiplicative node of
    /// the tree (its leaves and powers are a subset of the tree's), so the walk records all of them as refused when a session is
    /// given: each is refused by one lookup when the level by level treatment offers it.
    /// </para>
    /// </remarks>
    private MultiplicativeWalk WalkMultiplicativeTree(Expression tree, long exponent, ExpressionResourceBudget.Session? session, FlattenAdmissionStatistics? statistics, bool allowAtomic, int maxLeaves)
    {
        // Each node with its propagated exponent and its depth.
        var work = new Stack<(Expression Node, long Exponent, int Depth)>();
        // The composite nodes from the root to the node being examined, with the number of leaves met when each was entered.
        var path = new List<(Expression Node, int LeavesAtEntry)>();
        // The parameters met, by reference, and every multiplicative node walked (recorded when the tree does no global work).
        var parameters = new HashSet<ParameterExpression>(ReferenceEqualityComparer.Instance);
        List<Expression>? multiplicativeNodes = session is null ? null : [];
        bool globalWork = false;
        work.Push((tree, Math.Abs(exponent), 0));
        int leaves = 0;
        while (work.Count > 0)
        {
            (Expression node, long nodeExponent, int depth) = work.Pop();
            ExpressionResourceBudget.ConsumeStructuralVisit();
            if (statistics is not null) statistics.MultiplicativeWalkVisits++;
            if (path.Count > depth) path.RemoveRange(depth, path.Count - depth);

            bool leaf = node switch
            {
                ParameterExpression parameter => ReferenceEquals(parameter.Type, typeof(double)),
                ConstantExpression constant => IsAdmissibleMultiplicativeConstant(constant),
                _ => false,
            };

            switch (node)
            {
                case ParameterExpression or ConstantExpression when leaf:
                    if (++leaves > maxLeaves)
                    {
                        // Only the refusals of the full bound are facts about the node: the reduced bound of an inner node records nothing.
                        if (maxLeaves == MultiplicativeChainMaxLeaves) RecordMultiplicativeRefusals(path, leaves, bySize: true, session, statistics);
                        return MultiplicativeWalk.Refused;
                    }

                    if (node is ParameterExpression parameter && !parameters.Add(parameter)) globalWork = true;
                    continue;

                case BinaryExpression { NodeType: ExpressionType.Multiply or ExpressionType.Divide } binary when IsCrossedMultiplicativeNode(binary):
                    path.Add((binary, leaves));
                    multiplicativeNodes?.Add(binary);
                    work.Push((binary.Right, nodeExponent, depth + 1));
                    work.Push((binary.Left, nodeExponent, depth + 1));
                    continue;

                case UnaryExpression unary when IsOrdinaryUnaryNegate(unary) && ReferenceEquals(unary.Type, typeof(double)):
                    path.Add((unary, leaves));
                    work.Push((unary.Operand, nodeExponent, depth + 1));
                    continue;

                case BinaryExpression { NodeType: ExpressionType.Power, Right: ConstantExpression powerExponent } power
                    when IsOrdinaryBinaryArithmetic(power) && ReferenceEquals(power.Type, typeof(double)) && TryGetIntegerExponent(powerExponent, out long k):
                {
                    long magnitude = Math.Abs(k);
                    // A propagated exponent beyond the bound depends on the powers above: nothing is recorded.
                    if (magnitude != 0 && nodeExponent > MultiplicativeMaxExponent / magnitude) return MultiplicativeWalk.Refused;

                    // A power of a composite base is distributed, a power of exponent below 2 rewritten: global work. A power of a
                    // parameter or of a constant by an integer of at least 2 is a factor of the normal form as it stands.
                    if (k < 2 || power.Left is not (ParameterExpression or ConstantExpression)) globalWork = true;
                    path.Add((power, leaves));
                    work.Push((power.Left, nodeExponent * magnitude, depth + 1));
                    continue;
                }
            }

            // B4: in a prepared tree, one inert factor of another shape (a sum, a call, a power of a symbolic exponent) is kept as an
            // atomic factor, so it never keeps the other factors from being merged; it is never compared, merged or prepared again.
            if (allowAtomic && IsInertAtomicFactor(node))
            {
                if (++leaves > maxLeaves) return MultiplicativeWalk.Refused;
                continue;
            }

            // A local cause (a leaf, an operator, an exponent): every multiplicative node of the path contains it.
            RecordMultiplicativeRefusals(path, leaves, bySize: false, session, statistics);
            return MultiplicativeWalk.Refused;
        }

        if (globalWork) return MultiplicativeWalk.Admitted;

        // No global work: every multiplicative node of the tree has none either (§37.3).
        if (multiplicativeNodes is not null)
        {
            foreach (Expression node in multiplicativeNodes)
            {
                ExpressionResourceBudget.ConsumeStructuralVisit();
                if ((session!.FlattenMultiplicativeRefusals ??= new ExpressionNodeSet()).Add(node) && statistics is not null) statistics.MultiplicativeRecordedRefusals++;
            }
        }

        return MultiplicativeWalk.NoGlobalWork;
    }

    /// <summary>
    /// Records, in the table of <paramref name="session"/>, the multiplicative nodes of <paramref name="path"/> that a refused walk
    /// proved refused (see <see cref="MultiplicativeFlattenAdmission"/>).
    /// </summary>
    /// <param name="path">The composite nodes from the root of the walk to the refusing node, with the leaves met when each was entered.</param>
    /// <param name="leaves">The number of leaves met when the walk refused.</param>
    /// <param name="bySize">Whether the walk refused for its size (only the nodes proven to hold more leaves than the limit are recorded).</param>
    /// <param name="session">The session, or <see langword="null"/> to record nothing.</param>
    /// <param name="statistics">The opt-in counters of the thread, or <see langword="null"/>.</param>
    private void RecordMultiplicativeRefusals(List<(Expression Node, int LeavesAtEntry)> path, int leaves, bool bySize, ExpressionResourceBudget.Session? session, FlattenAdmissionStatistics? statistics)
    {
        if (session is null) return;
        foreach ((Expression node, int leavesAtEntry) in path)
        {
            if (node is not BinaryExpression { NodeType: ExpressionType.Multiply or ExpressionType.Divide }) continue;
            if (bySize && leaves - leavesAtEntry <= MultiplicativeChainMaxLeaves) continue;
            ExpressionResourceBudget.ConsumeStructuralVisit();
            if ((session.FlattenMultiplicativeRefusals ??= new ExpressionNodeSet()).Add(node) && statistics is not null) statistics.MultiplicativeRecordedRefusals++;
        }
    }

    /// <summary>
    /// Whether <paramref name="binary"/>, a <c>Multiply</c> or <c>Divide</c> node, is crossed by the multiplicative chains: of type
    /// <see cref="double"/>, crossed by the Flatten engine (<see cref="ExpressionTransformer.CanFlattenThrough"/>) and an ordinary
    /// operator (<see cref="IsOrdinaryBinaryArithmetic(BinaryExpression)"/>; a <see cref="double"/> division is a field division).
    /// </summary>
    /// <param name="binary">The node.</param>
    /// <returns><see langword="true"/> when it is crossed.</returns>
    private bool IsCrossedMultiplicativeNode(BinaryExpression binary)
        => ReferenceEquals(binary.Type, typeof(double)) && CanFlattenThrough(binary) && IsOrdinaryBinaryArithmetic(binary);

    /// <summary>
    /// Whether <paramref name="factor"/>, a prepared factor of no other shape of the normal form, may be kept as its atomic factor (B4):
    /// a framework node (an extension node is never read, ETC R4) whose evaluation the effect analysis proves inert, so that moving it
    /// among the other factors, raising it to an integer power or dropping it when its exponent cancels changes no observable evaluation.
    /// </summary>
    /// <param name="factor">The factor.</param>
    /// <returns><see langword="true"/> for an inert atomic factor.</returns>
    private static bool IsInertAtomicFactor(Expression factor)
        => factor is not (ConstantExpression or ParameterExpression)
            && !ExpressionOpacity.IsOpaque(factor)
            && ReferenceEquals(factor.Type, typeof(double))
            && ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(factor));

    /// <summary>Whether <paramref name="constant"/> is a finite non-zero boxed <see cref="double"/> of type <see cref="double"/>.</summary>
    /// <param name="constant">A leaf.</param>
    /// <returns><see langword="true"/> for an admissible constant.</returns>
    /// <remarks>A zero, an infinity and a <c>NaN</c> keep the historical identities and folds (<c>x * 0</c>, the <c>NaN</c> policy).</remarks>
    private static bool IsAdmissibleMultiplicativeConstant(ConstantExpression constant)
        => ReferenceEquals(constant.Type, typeof(double)) && constant.Value is double value && double.IsFinite(value) && value != 0;

    /// <summary>
    /// Reads an exponent that is a <see cref="double"/> constant holding an integer of magnitude at most
    /// <see cref="MultiplicativeMaxExponent"/>.
    /// </summary>
    /// <param name="exponent">The exponent node.</param>
    /// <param name="value">The integer exponent.</param>
    /// <returns><see langword="true"/> for such an exponent.</returns>
    private static bool TryGetIntegerExponent(ConstantExpression exponent, out long value)
    {
        value = 0;
        if (!ReferenceEquals(exponent.Type, typeof(double)) || exponent.Value is not double number || !double.IsFinite(number)) return false;
        if (Math.Abs(number) > MultiplicativeMaxExponent || Math.Floor(number) != number) return false;
        value = (long)number;
        return true;
    }

    /// <summary>Whether <paramref name="factor"/> is a composite factor tree: a crossed product or quotient, a negation or a power.</summary>
    /// <param name="factor">A prepared base.</param>
    /// <returns><see langword="true"/> for a composite tree.</returns>
    private bool IsCompositeMultiplicativeFactor(Expression factor) => factor switch
    {
        BinaryExpression { NodeType: ExpressionType.Multiply or ExpressionType.Divide } binary => IsCrossedMultiplicativeNode(binary),
        BinaryExpression { NodeType: ExpressionType.Power } => true,
        UnaryExpression unary => IsOrdinaryUnaryNegate(unary),
        _ => false,
    };

    /// <summary>
    /// The normal form of a multiplicative chain being analyzed: one signed integer exponent per parameter (positive in the
    /// numerator, negative in the denominator, in the order of their first occurrence), the folded constant coefficients of the
    /// direct and of the inverted factors, and the sign. A mutable value of one analysis.
    /// </summary>
    private sealed class MultiplicativeNormalForm
    {
        /// <summary>The parameters, in the order of their first occurrence.</summary>
        public readonly List<ParameterExpression> Bases = [];

        /// <summary>The sum of the exponents of the direct occurrences of each parameter of <see cref="Bases"/> (at least <c>0</c>).</summary>
        public readonly List<long> DirectExponents = [];

        /// <summary>The magnitude of the sum of the exponents of the inverted occurrences of each parameter (at least <c>0</c>).</summary>
        public readonly List<long> InverseExponents = [];

        /// <summary>The position of each parameter in <see cref="Bases"/>, by reference.</summary>
        public readonly Dictionary<ParameterExpression, int> Index = new(ReferenceEqualityComparer.Instance);

        /// <summary>The product of the direct constant factors, raised to their exponents.</summary>
        public double DirectCoefficient = 1;

        /// <summary>The product of the inverted constant factors, raised to their exponents.</summary>
        public double InverseCoefficient = 1;

        /// <summary>Whether the chain is negated (an odd number of negations raised to odd exponents).</summary>
        public bool Negated;

        /// <summary>The atomic factors of a prepared tree (B4, at most one), with their signed exponents: never merged.</summary>
        public readonly List<(Expression Factor, long Exponent)> Atomics = [];

        /// <summary>Adds <paramref name="exponent"/> to the exponent of <paramref name="parameter"/>.</summary>
        /// <param name="parameter">The parameter.</param>
        /// <param name="exponent">The signed exponent of the occurrence.</param>
        /// <returns><see langword="false"/> when the merged exponent exceeds <see cref="MultiplicativeMaxExponent"/>.</returns>
        public bool Add(ParameterExpression parameter, long exponent)
        {
            if (!Index.TryGetValue(parameter, out int position))
            {
                position = Bases.Count;
                Index.Add(parameter, position);
                Bases.Add(parameter);
                DirectExponents.Add(0);
                InverseExponents.Add(0);
            }

            List<long> side = exponent > 0 ? DirectExponents : InverseExponents;
            long merged = side[position] + Math.Abs(exponent);
            if (merged > MultiplicativeMaxExponent) return false;
            side[position] = merged;
            return true;
        }
    }

    /// <summary>
    /// Analyzes one factor tree raised to <paramref name="exponent"/> into <paramref name="form"/>: the exponent is propagated to the
    /// operands of a product, inverted for the inverted terms of a quotient (read from the Flatten engine's extraction), multiplied by
    /// the exponent of a power, kept through a negation (which negates the chain when it is odd); a parameter adds it to its exponent,
    /// a constant raised to it is folded into the coefficient of its side.
    /// </summary>
    /// <param name="factor">An admissible factor tree.</param>
    /// <param name="exponent">The signed exponent the tree is raised to.</param>
    /// <param name="form">The normal form being built.</param>
    /// <returns><see langword="false"/> when the tree is not admissible after all, or an exponent or a coefficient leaves its range.</returns>
    /// <remarks>
    /// Iterative, one structural visit per node; the products are never built. <c>(x ** m) ** n</c> gives <c>x</c> the exponent
    /// <c>m * n</c>, <c>(a * b) ** n</c> gives <c>a</c> and <c>b</c> the exponent <c>n</c>, <c>(a / b) ** n</c> gives <c>b</c> the
    /// exponent <c>-n</c>: the propagation of §37.5. A constant is raised with <see cref="double.Pow(double, double)"/>, as
    /// <see cref="PowerOfConstants"/> folds it, and multiplied in source order, as <see cref="NormalizeProductFactors"/> folds the
    /// coefficients of a product.
    /// </remarks>
    private bool AccumulateMultiplicativeFactor(Expression factor, long exponent, MultiplicativeNormalForm form)
    {
        var work = new Stack<(Expression Node, long Exponent)>();
        work.Push((factor, exponent));
        while (work.Count > 0)
        {
            (Expression node, long nodeExponent) = work.Pop();
            ExpressionResourceBudget.ConsumeStructuralVisit();
            switch (node)
            {
                case ParameterExpression parameter when ReferenceEquals(parameter.Type, typeof(double)):
                    if (nodeExponent != 0 && !form.Add(parameter, nodeExponent)) return false;
                    continue;

                case ConstantExpression constant when IsAdmissibleMultiplicativeConstant(constant):
                {
                    if (nodeExponent == 0) continue;
                    double value = (double)constant.Value!;
                    double raised = Math.Abs(nodeExponent) == 1 ? value : double.Pow(value, Math.Abs(nodeExponent));
                    if (nodeExponent > 0) form.DirectCoefficient *= raised;
                    else form.InverseCoefficient *= raised;
                    continue;
                }

                case BinaryExpression { NodeType: ExpressionType.Multiply or ExpressionType.Divide } binary when IsCrossedMultiplicativeNode(binary):
                {
                    if (!TryExtractFlattenedChain(binary, out FlattenedTerm[] terms)) return false;

                    // Pushed in reverse, so the terms are analyzed in source order (the first occurrences keep it).
                    for (int i = terms.Length - 1; i >= 0; i--)
                    {
                        work.Push((terms[i].Operand, terms[i].Operation == ExpressionType.Divide ? -nodeExponent : nodeExponent));
                    }

                    continue;
                }

                case UnaryExpression unary when IsOrdinaryUnaryNegate(unary) && ReferenceEquals(unary.Type, typeof(double)):
                    if ((nodeExponent & 1) != 0) form.Negated = !form.Negated;
                    work.Push((unary.Operand, nodeExponent));
                    continue;

                case BinaryExpression { NodeType: ExpressionType.Power, Right: ConstantExpression powerExponent } power
                    when IsOrdinaryBinaryArithmetic(power) && ReferenceEquals(power.Type, typeof(double)) && TryGetIntegerExponent(powerExponent, out long k):
                {
                    if (k != 0 && Math.Abs(nodeExponent) > MultiplicativeMaxExponent / Math.Abs(k)) return false;
                    work.Push((power.Left, nodeExponent * k));
                    continue;
                }
            }

            // B4: the atomic factor of a prepared tree, admitted by the walk (WalkMultiplicativeTree); a raw chain holds none.
            if (IsInertAtomicFactor(node))
            {
                form.Atomics.Add((node, nodeExponent));
                continue;
            }

            return false;
        }

        return true;
    }

    /// <summary>
    /// Rebuilds a normal form (§37.7): the product of the coefficient and of the parameters of positive exponent, divided by the
    /// product of the inverted coefficient and of the parameters of negative exponent, each product built by
    /// <see cref="BuildCanonicalProduct"/> (the canonical order of every product of the engine), each parameter raised to the
    /// magnitude of its exponent (<c>x</c> for <c>1</c>, <c>x ** n</c> otherwise), the parameters of exponent <c>0</c> dropped, and
    /// the sign outside, as <see cref="BuildOrientedNegation"/> places it.
    /// </summary>
    /// <param name="form">The analyzed chain.</param>
    /// <returns>The rebuilt chain, or <see langword="null"/> when a coefficient is not a finite non-zero value (an overflow or an
    /// underflow of the folded constants: the chain keeps its historical treatment).</returns>
    /// <remarks>
    /// <para>
    /// A constant coefficient <c>1</c> is dropped and <c>-1</c> becomes the sign, on either side; any other coefficient stays on its
    /// side, so <c>x / 3</c> is kept and never becomes <c>0.3333333333333333 * x</c>. A chain without any parameter left folds to the
    /// quotient of its coefficients (IEEE-754, as <see cref="DivisionOfConstants"/> folds it).
    /// </para>
    /// <para>
    /// The rebuilt chain is a fixed point: its leaves are parameters, admissible constants and integer powers of parameters, so the next
    /// call admits it again and analyzes it into the same normal form; a product of powers is never turned back into a power of a
    /// product (§37.8).
    /// </para>
    /// </remarks>
    private Expression? BuildMultiplicativeNormalForm(MultiplicativeNormalForm form)
    {
        double direct = form.DirectCoefficient;
        double inverse = form.InverseCoefficient;
        if (!double.IsFinite(direct) || direct == 0 || !double.IsFinite(inverse) || inverse == 0) return null;
        bool negated = form.Negated;

        var numerator = new List<Expression>();
        var denominator = new List<Expression>();
        bool cancels = !t_multiplicativeCancellationDisabled;
        for (int i = 0; i < form.Bases.Count; i++)
        {
            ParameterExpression parameter = form.Bases[i];
            long up = form.DirectExponents[i], down = form.InverseExponents[i];
            if (cancels)
            {
                // G2: the net exponent, on the side of its sign; a net 0 cancels the parameter (§37.9).
                long net = up - down;
                up = Math.Max(net, 0);
                down = Math.Max(-net, 0);
            }

            if (up > 0) numerator.Add(PowerOfParameter(parameter, up));
            if (down > 0) denominator.Add(PowerOfParameter(parameter, down));
        }

        foreach ((Expression atomic, long exponent) in form.Atomics)
        {
            // An exponent 0 drops the inert factor (x ** 0 = 1); a negative one places it in the denominator.
            if (exponent == 0) continue;
            long magnitude = Math.Abs(exponent);
            Expression factor = magnitude == 1 ? atomic : Expression.Power(atomic, Expression.Constant((double)magnitude));
            (exponent > 0 ? numerator : denominator).Add(factor);
        }

        if (numerator.Count == 0 && denominator.Count == 0)
        {
            double value = direct / inverse;
            if (!double.IsFinite(value) || value == 0) return null;
            return Expression.Constant(negated ? -value : value);
        }

        if (direct == -1)
        {
            direct = 1;
            negated = !negated;
        }

        if (inverse == -1)
        {
            inverse = 1;
            negated = !negated;
        }

        // The coefficient of a quotient of symbolic factors stays outside it, c * (n / d), the monomial the additive grouping and
        // factoring read (a coefficient and a factor), never (c * n) / d, where it would hide in the dividend (§37.7).
        bool outerCoefficient = direct != 1 && numerator.Count > 0 && denominator.Count > 0;
        if (direct != 1 && !outerCoefficient) numerator.Insert(0, Expression.Constant(direct));
        if (inverse != 1) denominator.Insert(0, Expression.Constant(inverse));

        Expression dividend = numerator.Count == 0 ? Expression.Constant(1.0) : BuildCanonicalProduct(numerator, record: false);
        Expression result = denominator.Count == 0 ? dividend : Expression.Divide(dividend, BuildCanonicalProduct(denominator, record: false));
        if (outerCoefficient) result = Expression.Multiply(Expression.Constant(direct), result);
        return negated ? BuildOrientedNegation(result) : result;
    }
}
