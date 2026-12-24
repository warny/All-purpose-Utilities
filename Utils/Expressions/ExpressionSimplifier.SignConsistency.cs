using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// The consistency of the finalization and of the orientation of factorings (mission K/N/F,
/// <c>docs/expressions/SimplifierFlatten.md</c> §26): the finishing of a growing factored coefficient (K), the orientation of a
/// negated sum (N) and the orientation of an extracted numeric factor (F).
/// </summary>
public partial class ExpressionSimplifier
{
    /// <summary>
    /// The number of terms up to which the coefficient of a binary factoring whose terms are all added is canonicalized (K,
    /// <see cref="CanonicalizeFactoredCoefficient"/>). A longer coefficient keeps the historical node, so a chain whose coefficient
    /// grows by one term per level (the <c>dagfactor</c> family of §14.8) pays at most this many terms per level, never the whole
    /// coefficient: the added work is bounded by a constant per factoring.
    /// </summary>
    internal const int FinishedCoefficientTerms = 16;

    /// <summary>Backing field of <see cref="FactoredCoefficientFinishingDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_factoredCoefficientFinishingDisabled;

    /// <summary>Backing field of <see cref="NegatedSumOrientationDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_negatedSumOrientationDisabled;

    /// <summary>Backing field of <see cref="FactorOrientationDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_factorOrientationDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the coefficient of a binary factoring whose terms are all added keeps the historical
    /// node whatever its size (K off, as on <c>master</c> <c>b44a1c07</c>). Audits and tests only. <see langword="false"/> by default.
    /// </summary>
    internal static bool FactoredCoefficientFinishingDisabled
    {
        get => t_factoredCoefficientFinishingDisabled;
        set => t_factoredCoefficientFinishingDisabled = value;
    }

    /// <summary>
    /// Gets or sets, for this thread, whether the negation of a sum keeps its node whatever the orientation of its terms (N off, as
    /// on <c>master</c> <c>b44a1c07</c>). Audits and tests only. <see langword="false"/> by default.
    /// </summary>
    internal static bool NegatedSumOrientationDisabled
    {
        get => t_negatedSumOrientationDisabled;
        set => t_negatedSumOrientationDisabled = value;
    }

    /// <summary>
    /// Gets or sets, for this thread, whether a factored numeric factor keeps the sign of its holders (F off, as on <c>master</c>
    /// <c>b44a1c07</c>). Audits and tests only. <see langword="false"/> by default.
    /// </summary>
    internal static bool FactorOrientationDisabled
    {
        get => t_factorOrientationDisabled;
        set => t_factorOrientationDisabled = value;
    }

    /// <summary>
    /// Gets or sets, for this thread, every switch of the mission at once: <see langword="true"/> gives the engine of
    /// <c>master</c> <c>b44a1c07</c>, the reference of the <c>reference</c> campaign. Reads <see langword="true"/> only when the
    /// three switches are set.
    /// </summary>
    internal static bool FactoringSignConsistencyDisabled
    {
        get => t_factoredCoefficientFinishingDisabled && t_negatedSumOrientationDisabled && t_factorOrientationDisabled;
        set
        {
            t_factoredCoefficientFinishingDisabled = value;
            t_negatedSumOrientationDisabled = value;
            t_factorOrientationDisabled = value;
        }
    }

    /// <summary>
    /// Whether the coefficients <paramref name="left"/> and <paramref name="right"/> of a binary factoring hold together at most
    /// <see cref="FinishedCoefficientTerms"/> terms through ordinary additions (K), counted without allocating.
    /// </summary>
    /// <param name="left">The left coefficient, a prepared operand or the coefficient of an earlier factoring.</param>
    /// <param name="right">The right coefficient.</param>
    /// <returns><see langword="true"/> when the coefficient is small enough to be canonicalized and its terms are atomic.</returns>
    /// <remarks>
    /// <para>
    /// The walk is iterative, over a fixed stack of <see cref="CoefficientWalkNodes"/> + 2 entries held on the call stack
    /// (<see cref="CoefficientWalkStack"/>): no allocation, no recursion. It counts every node it pops, additions included, and
    /// stops as soon as <see cref="CoefficientWalkNodes"/> nodes are visited, more than <see cref="FinishedCoefficientTerms"/> terms
    /// are found or a term is not atomic, so its work is bounded whatever the shape: a left-associated chain of any depth stops
    /// after <see cref="CoefficientWalkNodes"/> additions (the first version recursed down the left operands before counting any
    /// term, an unbounded depth), a balanced tree or a right spine likewise, and a shared subtree is counted once per occurrence,
    /// as the canonicalization would collect it, so an additive DAG stops at the same number of visits. A coefficient of
    /// <c>t</c> terms holds <c>t - 1</c> additions per operand, at most <c>2 * 16 - 2 = 30</c> nodes for 16 terms in two
    /// operands, so the visit cap never refuses an admissible coefficient: the decisions are those of a count of the terms.
    /// </para>
    /// <para>
    /// Only node types and runtime reflection objects are read (<see cref="IsOrdinaryBinaryArithmetic(BinaryExpression)"/>);
    /// <see cref="IsAtomicCoefficientTerm"/> recurses at most <see cref="AtomicTermDepth"/> levels per term.
    /// </para>
    /// </remarks>
    internal static bool HasFewCoefficientTerms(Expression left, Expression right) => HasFewCoefficientTerms(left, right, out _, out _);

    /// <summary>The largest number of nodes <see cref="HasFewCoefficientTerms(Expression, Expression, out int)"/> visits.</summary>
    internal const int CoefficientWalkNodes = 2 * FinishedCoefficientTerms;

    /// <summary>The stack of the coefficient walk, held inline (no allocation).</summary>
    [System.Runtime.CompilerServices.InlineArray(CoefficientWalkNodes + 2)]
    private struct CoefficientWalkStack
    {
        /// <summary>The first element (the others follow it inline).</summary>
        private Expression? _element;
    }

    /// <summary>
    /// <see cref="HasFewCoefficientTerms(Expression, Expression)"/>, with the number of nodes the walk visited (tests and audits).
    /// </summary>
    /// <param name="left">The left coefficient.</param>
    /// <param name="right">The right coefficient.</param>
    /// <param name="visited">Receives the number of nodes visited, never more than <see cref="CoefficientWalkNodes"/>.</param>
    /// <returns><see langword="true"/> when the coefficient holds at most <see cref="FinishedCoefficientTerms"/> atomic terms.</returns>
    internal static bool HasFewCoefficientTerms(Expression left, Expression right, out int visited) => HasFewCoefficientTerms(left, right, out visited, out _);

    /// <summary>
    /// <see cref="HasFewCoefficientTerms(Expression, Expression)"/>, telling also whether a term is a product or a quotient: a
    /// coefficient of parameters and constants only has no common factor to find (two holders of one factor are two identical
    /// parameters, merged as monomials first; the constants are aggregated into one), so its canonicalization needs no factoring
    /// of the common factors (P2.4 of the review, about 20 % of the work of K at 16 terms).
    /// </summary>
    /// <param name="left">The left coefficient.</param>
    /// <param name="right">The right coefficient.</param>
    /// <param name="visited">Receives the number of nodes visited.</param>
    /// <param name="hasProducts">Receives whether a term is a product or a quotient.</param>
    /// <returns><see langword="true"/> when the coefficient holds at most <see cref="FinishedCoefficientTerms"/> atomic terms.</returns>
    internal static bool HasFewCoefficientTerms(Expression left, Expression right, out int visited, out bool hasProducts)
        => HasFewCoefficientTerms(left, right, false, out visited, out hasProducts, out _);

    /// <summary>
    /// The bounded walk of the coefficient admissions (K, and the constant calls of gen#402): one walk, its term count and its visit cap
    /// shared by both coefficients, stopping at the first term past <see cref="FinishedCoefficientTerms"/>, at the first term refused,
    /// and at <see cref="CoefficientWalkNodes"/> nodes (R16, mission FLATTEN-SUBCACHE-FINAL-R16).
    /// </summary>
    /// <param name="left">The left coefficient.</param>
    /// <param name="right">The right coefficient.</param>
    /// <param name="admitsConstantCalls">
    /// Whether a term may also be an inert call whose arguments are all constants (<see cref="IsConstantCallTerm"/>); with
    /// <see langword="false"/>, the historical K admission.
    /// </param>
    /// <param name="visited">Receives the number of nodes visited, never more than <see cref="CoefficientWalkNodes"/>.</param>
    /// <param name="hasProducts">Receives whether an atomic term is a product or a quotient.</param>
    /// <param name="hasConstantCalls">Receives whether a term is a constant call.</param>
    /// <returns><see langword="true"/> when the coefficient holds at most <see cref="FinishedCoefficientTerms"/> admitted terms.</returns>
    /// <remarks>
    /// The constant-call admission of gen#402 collected every additive term of both coefficients before checking the bound (R16): a
    /// coefficient of <c>n</c> terms put <c>n</c> terms in a list to be refused. It now shares this walk: an admitted coefficient of at
    /// most 16 terms holds at most 30 additions and leaves, within the cap, so the decisions are those of the collection; a refused one
    /// costs at most <see cref="CoefficientWalkNodes"/> visits, whatever its size or the sharing of its nodes (each occurrence of a
    /// shared node is one visit). The walk is iterative on an inline stack and allocates nothing; its work is a constant per factoring,
    /// and since mission M1 (L-19) each visit consumes one structural visit of the operation (<see cref="ShapeFactoredCoefficient"/>, of
    /// which this is the K part alone, without composite terms). Only node types, runtime reflection objects and, for a call, its effect
    /// analysis are read.
    /// </remarks>
    internal static bool HasFewCoefficientTerms(Expression left, Expression right, bool admitsConstantCalls, out int visited, out bool hasProducts, out bool hasConstantCalls)
    {
        CoefficientShape shape = ShapeFactoredCoefficient(left, right, null, admitsConstantCalls, admitsCompositeTerms: false);
        visited = shape.AdmissionVisits;
        hasProducts = shape.HasProducts;
        hasConstantCalls = shape.HasConstantCalls;
        return shape.Admitted;
    }

    /// <summary>
    /// What the single walk of a factored coefficient (<see cref="ShapeFactoredCoefficient"/>) proves about it (mission M1, L-19). Data
    /// only.
    /// </summary>
    internal readonly record struct CoefficientShape
    {
        /// <summary>
        /// Gets whether the coefficient is a sum of added terms: no ordinary subtraction or negation is reachable through its ordinary
        /// additions and it holds fewer than two constants of its type (the <c>added</c> condition of
        /// <see cref="CanonicalizeFactoredCoefficient"/>). Always <see langword="true"/> when the walk does not scan for them.
        /// </summary>
        public bool Added { get; init; }

        /// <summary>
        /// Gets whether the K admission accepts the coefficient: at most <see cref="FinishedCoefficientTerms"/> terms, each admitted, within
        /// <see cref="CoefficientWalkNodes"/> visits. Meaningful only when <see cref="Added"/> holds.
        /// </summary>
        public bool Admitted { get; init; }

        /// <summary>Gets the nodes the K admission visited, up to its decision (never more than <see cref="CoefficientWalkNodes"/>).</summary>
        public int AdmissionVisits { get; init; }

        /// <summary>Gets the nodes visited after the K decision to establish <see cref="Added"/> (the work of the former separate walks).</summary>
        public int ScanVisits { get; init; }

        /// <summary>Gets whether an atomic term is a product or a quotient.</summary>
        public bool HasProducts { get; init; }

        /// <summary>Gets whether a term is an inert call of constant arguments (gen#402).</summary>
        public bool HasConstantCalls { get; init; }

        /// <summary>
        /// Gets whether an admitted composite term holds a call of constant arguments (<c>x * cos(0.5)</c>), as reported by the size walk
        /// of <see cref="IsCompositeCoefficientTerm"/> (review R12 of #745). Kept apart from <see cref="HasConstantCalls"/>, which keeps its
        /// historical meaning (a term that is itself a constant call, the gen#402 admission and its counter).
        /// </summary>
        public bool HasNestedConstantCalls { get; init; }

        /// <summary>Gets whether a term is a small inert composite term (KM, <see cref="IsCompositeCoefficientTerm"/>).</summary>
        public bool HasCompositeTerms { get; init; }

        /// <summary>
        /// Gets the composite term whose sum factor is also a sub-sum of the coefficient, when it is the only reason of the refusal (the
        /// KM sub-sum guard, <see cref="HasSpineSumFactor"/>); <see langword="null"/> otherwise (mission M2, review R4).
        /// </summary>
        public Expression? SpineSumTerm { get; init; }
    }

    /// <summary>
    /// The single walk of the coefficient <c>left + right</c> of a binary factoring (mission M1, L-19): whether it is a sum of added terms
    /// (no subtraction, no negation, fewer than two constants) and whether the K admission accepts it, in one pass, each visit charged.
    /// </summary>
    /// <param name="left">The left coefficient.</param>
    /// <param name="right">The right coefficient.</param>
    /// <param name="type">
    /// The type of the coefficient, whose constants are counted, when the walk also establishes <see cref="CoefficientShape.Added"/>;
    /// <see langword="null"/> for the K admission alone (<see cref="HasFewCoefficientTerms(Expression, Expression, bool, out int, out bool, out bool)"/>).
    /// </param>
    /// <param name="admitsConstantCalls">Whether a term may be an inert call whose arguments are all constants (<see cref="IsConstantCallTerm"/>).</param>
    /// <param name="admitsCompositeTerms">Whether a term may be a small inert composite term (KM, <see cref="IsCompositeCoefficientTerm"/>).</param>
    /// <returns>The shape of the coefficient.</returns>
    /// <remarks>
    /// <para>
    /// <b>Why.</b> <see cref="CanonicalizeFactoredCoefficient"/> walked the coefficient four times before its bounded K walk: two
    /// recursive, uncharged walks of <c>HasAdditiveNegation</c> and two of <c>CountAdditiveConstants</c>, over the whole additive spine
    /// whatever its size, occurrence by occurrence on a shared spine (L-19). The decision is now one walk. The K admission is decided in
    /// its first <see cref="CoefficientWalkNodes"/> visits exactly as before (the same order, the same refusals, the same visit count,
    /// <see cref="CoefficientShape.AdmissionVisits"/>); the walk goes on past that decision only while <see cref="CoefficientShape.Added"/>
    /// is still unknown, and stops at the first subtraction, negation or second constant, which settle it.
    /// </para>
    /// <para>
    /// <b>Historical decision kept.</b> The walk does not refuse a long coefficient it has not fully scanned: a sum whose subtraction lies
    /// past the K bound is still a coefficient with a negation, canonicalized as before; a sum without one is still kept as built past the
    /// bound. So the decisions are those of the former walks; only their cost changes.
    /// </para>
    /// <para>
    /// <b>Cost.</b> Every visit consumes one structural visit of the operation (the former walks consumed none; the visits are the work
    /// they did). Past <see cref="CoefficientWalkNodes"/> visits the scan memoizes the additions it has crossed (by reference, with
    /// whether they hold a constant): a shared addition met again is decided at once (it holds no negation, or the walk would have
    /// stopped; a constant it holds would be the second), so a DAG is scanned in time linear in its distinct nodes, never expanded. The
    /// first part runs on the inline stack (no allocation); the scan allocates its stack and memo only when it is reached.
    /// </para>
    /// <para>
    /// Only node types and runtime reflection objects are read (<see cref="IsOrdinaryBinaryArithmetic(BinaryExpression)"/>,
    /// <see cref="IsOrdinaryUnaryNegate"/>); a term is classified by <see cref="IsAtomicCoefficientTerm"/>, <see cref="IsConstantCallTerm"/>
    /// and <see cref="IsCompositeCoefficientTerm"/>, the last two only while the K admission is undecided.
    /// </para>
    /// </remarks>
    internal static CoefficientShape ShapeFactoredCoefficient(Expression left, Expression right, Type? type, bool admitsConstantCalls, bool admitsCompositeTerms)
    {
        bool scans = type is not null;
        int visited = 0;
        int admissionVisits = 0;
        bool pending = true;
        bool admitted = false;
        bool hasProducts = false;
        bool hasConstantCalls = false;
        bool hasCompositeTerms = false;
        bool hasNestedConstantCalls = false;
        Expression? spineSumTerm = null;
        int terms = 0;
        int constants = 0;
        var stack = new CoefficientWalkStack();
        int count = 0;
        stack[count++] = right;
        stack[count++] = left;
        Expression? overflow = null;

        // KM sub-sum guard: the additions crossed and the composite products or quotients admitted while the K admission is undecided
        // (at most CoefficientWalkNodes visits, so the inline arrays suffice).
        var spine = new CoefficientWalkStack();
        int spineCount = 0;
        var composites = new CoefficientWalkStack();
        int compositeCount = 0;
        while (count > 0)
        {
            if (pending && visited == CoefficientWalkNodes)
            {
                // The historical visit cap: the K admission refuses before visiting one more node.
                pending = false;
                admissionVisits = visited;
            }

            if (!pending && (!scans || visited >= CoefficientWalkNodes)) break;

            Expression node = stack[--count]!;
            stack[count] = null;
            visited++;
            ExpressionResourceBudget.ConsumeIterativeStructuralVisits(1);
            if (node is BinaryExpression { NodeType: ExpressionType.Add } addition && IsOrdinaryBinaryArithmetic(addition))
            {
                // Both operands wait on the stack; past its capacity the K admission refuses and the scan goes on from this node.
                if (count + 2 > CoefficientWalkNodes + 2)
                {
                    if (pending)
                    {
                        pending = false;
                        admissionVisits = visited;
                    }

                    overflow = addition;
                    break;
                }

                if (pending) spine[spineCount++] = addition;
                stack[count++] = addition.Right;
                stack[count++] = addition.Left;
                continue;
            }

            if (scans && IsAdditiveNegation(node)) return NotAdded(visited, admissionVisits, pending);
            if (scans && IsAggregatableConstant(node, type!) && ++constants >= 2) return NotAdded(visited, admissionVisits, pending);
            if (!pending) continue;

            if (++terms > FinishedCoefficientTerms)
            {
                pending = false;
                admissionVisits = visited;
                continue;
            }

            if (IsAtomicCoefficientTerm(node, AtomicTermDepth))
            {
                hasProducts |= node is BinaryExpression;
                continue;
            }

            if (admitsConstantCalls && IsConstantCallTerm(node))
            {
                hasConstantCalls = true;
                continue;
            }

            if (admitsCompositeTerms && IsCompositeCoefficientTerm(node, out bool nestedConstantCalls))
            {
                hasCompositeTerms = true;
                hasNestedConstantCalls |= nestedConstantCalls;
                if (node is not MethodCallExpression) composites[compositeCount++] = node;
                continue;
            }

            pending = false;
            admissionVisits = visited;
        }

        if (pending)
        {
            // The whole coefficient was walked within the bounds: every term is admitted, unless a composite product or quotient has a
            // sum factor that is also a sub-sum of the coefficient (the monomial merge would flatten it and lose the common factor).
            admitted = true;
            admissionVisits = visited;
            for (int index = 0; index < compositeCount; index++)
            {
                if (!HasSpineSumFactor(composites[index]!, spine, spineCount)) continue;

                // Mission M2 (review R4): the first refusing term is recorded, so that K can hand it to the recognition of E; a second one
                // keeps the refusal whatever E can do.
                spineSumTerm = spineSumTerm is null ? composites[index] : null;
                admitted = false;
                if (spineSumTerm is null) break;
            }
        }

        int scanVisits = 0;
        if (scans && (count > 0 || overflow is not null))
        {
            // The rest of the spine, past the K decision: scanned for a negation or a second constant only.
            var rest = new List<Expression>(count + 1);
            if (overflow is not null) rest.Add(overflow);
            for (int index = count - 1; index >= 0; index--) rest.Add(stack[index]!);
            if (!ScanAdditiveSpine(rest, type!, ref constants, ref scanVisits)) return NotAdded(visited + scanVisits, admissionVisits, false);
        }

        return new CoefficientShape
        {
            Added = true,
            Admitted = admitted,
            AdmissionVisits = admissionVisits,
            ScanVisits = Math.Max(0, visited - admissionVisits) + scanVisits,
            HasProducts = hasProducts,
            HasConstantCalls = hasConstantCalls,
            HasCompositeTerms = hasCompositeTerms,
            HasNestedConstantCalls = hasNestedConstantCalls,
            SpineSumTerm = spineSumTerm,
        };

        static CoefficientShape NotAdded(int visited, int admissionVisits, bool pending)
        {
            int admission = pending ? visited : admissionVisits;
            return new CoefficientShape { Added = false, AdmissionVisits = admission, ScanVisits = visited - admission };
        }
    }

    /// <summary>
    /// Whether <paramref name="node"/> is an ordinary subtraction or negation, the operators that make a coefficient not a sum of added
    /// terms (the former <c>HasAdditiveNegation</c>), by type tests and provenance only.
    /// </summary>
    /// <param name="node">A node of the additive spine of a coefficient, not an ordinary addition.</param>
    /// <returns><see langword="true"/> for such a node.</returns>
    private static bool IsAdditiveNegation(Expression node)
        => node is BinaryExpression { NodeType: ExpressionType.Subtract } subtraction ? IsOrdinaryBinaryArithmetic(subtraction)
            : node is UnaryExpression unary && IsOrdinaryUnaryNegate(unary);

    /// <summary>
    /// Scans the rest of an additive spine for an ordinary subtraction or negation, or for constants of <paramref name="type"/> up to
    /// a second one (mission M1, L-19): the part of <see cref="ShapeFactoredCoefficient"/> past its bounded first part.
    /// </summary>
    /// <param name="roots">The nodes left to scan, in the order of the walk.</param>
    /// <param name="type">The type of the coefficient.</param>
    /// <param name="constants">The constants counted so far, updated; the scan stops at two.</param>
    /// <param name="visits">The nodes visited, updated (memoized additions met again included).</param>
    /// <returns><see langword="false"/> when a negation or a second constant is found.</returns>
    /// <remarks>
    /// Iterative (no recursion, whatever the depth of the spine), one structural visit per node. An addition is memoized once its
    /// operands are scanned, with whether it holds a constant: met again, it holds no negation (the scan would have stopped), and a
    /// constant it holds is a second occurrence, so it is decided without being walked again. The memo is by reference, so the scan of a
    /// shared spine is linear in its distinct additions; the decisions are those of a walk of every occurrence.
    /// </remarks>
    private static bool ScanAdditiveSpine(List<Expression> roots, Type type, ref int constants, ref int visits)
    {
        var memo = new Dictionary<Expression, bool>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<(Expression Node, int ConstantsAtEntry, bool Exit)>();
        for (int index = roots.Count - 1; index >= 0; index--) pending.Push((roots[index], 0, false));
        while (pending.Count > 0)
        {
            (Expression node, int constantsAtEntry, bool exit) = pending.Pop();
            if (exit)
            {
                memo[node] = constants > constantsAtEntry;
                continue;
            }

            visits++;
            ExpressionResourceBudget.ConsumeIterativeStructuralVisits(1);
            if (node is BinaryExpression { NodeType: ExpressionType.Add } addition && IsOrdinaryBinaryArithmetic(addition))
            {
                if (memo.TryGetValue(addition, out bool holdsConstant))
                {
                    // Its first occurrence counted at least one constant, so this one makes two.
                    if (holdsConstant && ++constants >= 2) return false;
                    continue;
                }

                pending.Push((addition, constants, true));
                pending.Push((addition.Right, 0, false));
                pending.Push((addition.Left, 0, false));
                continue;
            }

            if (IsAdditiveNegation(node)) return false;
            if (IsAggregatableConstant(node, type) && ++constants >= 2) return false;
        }

        return true;
    }

    /// <summary>A leaf paired with a single term for the bounded walk of <see cref="HasFewExtractionNodes(Expression, Expression, out int)"/>.</summary>
    private static readonly Expression s_compositeTermLeaf = Expression.Constant(0.0);

    /// <summary>
    /// Whether a term of a factored coefficient that is neither atomic nor a constant call is a small inert composite term (mission M1,
    /// KM): at most <see cref="ExtractionNodes"/> - 1 nodes, each a parameter, a constant, an ordinary arithmetic operator, an ordinary
    /// negation or a static call of a runtime method (the domain of <see cref="HasFewExtractionNodes(Expression, Expression, out int)"/>), whose whole evaluation the
    /// effect analysis proves inert (<see cref="ExpressionEffectAnalysis.IsInert"/>): <c>Sin(x)</c>, <c>Sin(x + y)</c>,
    /// <c>y * (1 + x)</c>, <c>z / (y * x ** 5)</c>.
    /// </summary>
    /// <param name="term">A term of the coefficient.</param>
    /// <param name="constantCalls">Receives whether the term holds a call of constant arguments, told by the same size walk (review R12
    /// of #745); meaningful when the term is admitted.</param>
    /// <returns><see langword="true"/> for such a term.</returns>
    /// <remarks>
    /// <para>
    /// A coefficient holding such a term is canonicalized with <see cref="AdditiveFactoring.Monomials"/> only (ordered, constants
    /// aggregated, identical monomials merged, opposite terms cancelled): the common factors are not searched, so the factor probes the
    /// K refusal protects (diff#3627) never compare a composite term. The term is not simplified again: it is a part of a prepared
    /// operand of the rule.
    /// </para>
    /// <para>
    /// The size walk reads node types and runtime reflection objects only (provenance first, S5 A-10; an extension node, a conversion, a
    /// member access, an instance call or a call of a foreign method refuses the term without being read further, ETC R4); the effect
    /// analysis runs only on a term the walk accepted, so on at most that many nodes. The size walk consumes one structural visit per
    /// node. The caller also refuses such terms while user code is reachable in the operation (the guard of DUAL, OCE-I and SIGN-P3).
    /// </para>
    /// <para>
    /// A product or a quotient whose sum factor is also a sub-sum of the coefficient (<c>(a + b) + y * (a + b)</c>, which the binary rules
    /// of the next call factor into <c>(1 + y) * (a + b)</c>) refuses the admission: the monomial merge would flatten the sub-sum and lose
    /// the common factor (<see cref="HasSpineSumFactor"/>, decided by <see cref="ShapeFactoredCoefficient"/> once the walk is complete). A
    /// call is one factor: two equal calls are merged as identical monomials, as <c>AdditionOfEqualsElements</c> merges them.
    /// </para>
    /// </remarks>
    private static bool IsCompositeCoefficientTerm(Expression term, out bool constantCalls)
        => HasFewExtractionNodes(term, s_compositeTermLeaf, out _, out constantCalls)
            && ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(term));

    /// <summary>
    /// Whether a sum reached from <paramref name="term"/> through its products, quotients and negations (one of its sum factors) is
    /// structurally equal to one of the additions of the coefficient spine (mission M1, KM sub-sum guard).
    /// </summary>
    /// <param name="term">A composite product or quotient of the coefficient, at most <see cref="ExtractionNodes"/> - 1 nodes.</param>
    /// <param name="spine">The additions of the coefficient crossed by the walk.</param>
    /// <param name="spineCount">The number of additions in <paramref name="spine"/>.</param>
    /// <returns><see langword="true"/> when the term shares a sum factor with the spine.</returns>
    /// <remarks>
    /// Iterative, bounded by the size of the term and of the spine (at most <see cref="CoefficientWalkNodes"/> each); the comparison is
    /// <see cref="ExpressionComparer.StructuralEqualsRaw"/>, which runs no user code (the additive-grouping equality). Each factor visited
    /// consumes one structural visit.
    /// </remarks>
    private static bool HasSpineSumFactor(Expression term, CoefficientWalkStack spine, int spineCount)
    {
        var factors = new CoefficientWalkStack();
        int count = 0;
        factors[count++] = term;
        while (count > 0)
        {
            Expression node = factors[--count]!;
            factors[count] = null;
            ExpressionResourceBudget.ConsumeIterativeStructuralVisits(1);
            switch (node)
            {
                case BinaryExpression { NodeType: ExpressionType.Multiply or ExpressionType.Divide } product when count + 2 <= CoefficientWalkNodes + 2:
                    factors[count++] = product.Right;
                    factors[count++] = product.Left;
                    break;
                case UnaryExpression { NodeType: ExpressionType.Negate } negation when count < CoefficientWalkNodes + 2:
                    factors[count++] = negation.Operand;
                    break;
                case BinaryExpression { NodeType: ExpressionType.Add or ExpressionType.Subtract } sum:
                    for (int index = 0; index < spineCount; index++)
                    {
                        if (ExpressionComparer.StructuralEqualsRaw(sum, spine[index])) return true;
                    }

                    break;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a term of a factored coefficient is an inert call whose arguments are all constants (gen#402): a constant the canonical
    /// order places. The arguments are read before the effect analysis, so a call refused on them costs no analysis.
    /// </summary>
    /// <param name="term">A term of the coefficient.</param>
    /// <returns><see langword="true"/> for such a call.</returns>
    private static bool IsConstantCallTerm(Expression term)
    {
        if (term is not MethodCallExpression call) return false;
        for (int i = 0; i < call.Arguments.Count; i++)
        {
            if (call.Arguments[i] is not ConstantExpression) return false;
        }

        return IsInertAtomicFactor(call);
    }

    /// <summary>The depth of the products and quotients <see cref="IsAtomicCoefficientTerm"/> admits.</summary>
    private const int AtomicTermDepth = 3;

    /// <summary>
    /// Whether a term of a factored coefficient is a parameter, a constant, or an ordinary product or quotient of them at most
    /// <paramref name="depth"/> levels deep (K): a term on which the rules of the next call do nothing beyond what the
    /// canonicalization of the coefficient does (merging identical monomials, factoring common factors, ordering).
    /// </summary>
    /// <param name="term">A term of the coefficient.</param>
    /// <param name="depth">The remaining depth.</param>
    /// <returns><see langword="true"/> for such a term.</returns>
    /// <remarks>
    /// A term holding a sum, a call or a negation is refused: canonicalizing the coefficient around it gives a form that the next
    /// call still rewrites, and that a factor probe may recognize where the historical node is not recognized (diff#3627, whose
    /// coefficient <c>(z * (1 - x)) + (1 + (z * (x - 1)))</c> is equal to <c>1</c>: canonicalized, it let the next factoring take
    /// it as a factor of the whole chain, a result that is no fixed point). Only node types are read.
    /// </remarks>
    private static bool IsAtomicCoefficientTerm(Expression term, int depth) => term switch
    {
        ParameterExpression or ConstantExpression => true,
        BinaryExpression { NodeType: ExpressionType.Multiply or ExpressionType.Divide } binary
            => depth > 0 && IsOrdinaryBinaryArithmetic(binary) && IsAtomicCoefficientTerm(binary.Left, depth - 1) && IsAtomicCoefficientTerm(binary.Right, depth - 1),
        _ => false,
    };

    /// <summary>
    /// The orientation of an extracted numeric factor (F): the magnitude of a negative factorable coefficient, or
    /// <see langword="null"/> when <paramref name="factor"/> keeps its sign.
    /// </summary>
    /// <param name="factor">The common factor a binary factoring recognized.</param>
    /// <returns>The positive factor, of the same type, or <see langword="null"/>.</returns>
    /// <remarks>
    /// <para>
    /// A binary factoring takes its factor from the physical pair it receives: <c>(-2*x) - (-2*y)</c> gave <c>-2 * (x - y)</c>
    /// while <c>(-2*x) + (2*y)</c>, the same value with the sign carried elsewhere, gave <c>2 * (y - x)</c> through the global
    /// factoring, which already indexes the coefficients by their magnitude. The factored numeric factor is now always the magnitude
    /// (<see cref="CoefficientMagnitude"/>), and the sign of every holder moves to its residue: the orientation of the result then
    /// depends on the logical signs of the terms only, decided by the canonicalization of the residues (a sum whose residues are
    /// all subtracted is negated as a whole, <see cref="IsSubtractedCoefficient"/>, as the global factoring negates a group of
    /// subtracted residues).
    /// </para>
    /// <para>
    /// Admitted: a finite factorable constant (<see cref="IsFactorableCoefficient"/>) of an inert arithmetic type whose magnitude
    /// differs from it, that is a negative <see cref="int"/>, <see cref="long"/>, <see cref="float"/> or <see cref="double"/> other
    /// than a minimal integer. <see cref="short"/> is not: <see cref="CoefficientMagnitude"/> does not index it, so the global
    /// factoring never equalizes <c>2</c> and <c>-2</c> in that type either, and both factorings keep the sign there. Only the
    /// boxed primitive is read.
    /// </para>
    /// </remarks>
    private ConstantExpression? OrientFactor(Expression factor)
    {
        if (t_factorOrientationDisabled || !StabilizesRebuiltForms) return null;
        if (factor is not ConstantExpression { Value: { } value } constant || !IsInertArithmeticType(constant.Type) || value.GetType() != constant.Type) return null;
        if (!IsFactorableCoefficient(value)) return null;
        object magnitude = CoefficientMagnitude(value);
        return Equals(magnitude, value) ? null : Expression.Constant(magnitude, constant.Type);
    }

    /// <summary>
    /// Builds the factored product of a binary factoring with the orientation of F: <c>(leftCoefficient op rightCoefficient) *
    /// factor</c>, written with the magnitude of a negative numeric factor and the opposite coefficient.
    /// </summary>
    /// <param name="nodeType"><see cref="ExpressionType.Add"/> or <see cref="ExpressionType.Subtract"/>.</param>
    /// <param name="leftCoefficient">The coefficient of the left term.</param>
    /// <param name="rightCoefficient">The coefficient of the right term.</param>
    /// <param name="factor">The common factor.</param>
    /// <returns>The factored product.</returns>
    /// <remarks>
    /// <c>(-m) * (l - r)</c> is <c>m * (r - l)</c> and <c>(-m) * (l + r)</c> is <c>m * ((-l) - r)</c>: the negation of the factor
    /// and of the coefficient are exact (two's complement integers form a ring, IEEE-754 negation only flips a sign bit and the
    /// rounding of a sum is symmetric), so only the representation changes. The negated left coefficient goes through
    /// <see cref="BuildNegation"/>, which folds a constant and removes a double negation; the coefficient is then built and
    /// finalized by <see cref="BuildFactoredProduct"/> exactly as before. Nothing is evaluated, compared or traversed here.
    /// </remarks>
    private Expression BuildOrientedFactoredProduct(ExpressionType nodeType, Expression leftCoefficient, Expression rightCoefficient, Expression factor)
    {
        if (OrientFactor(factor) is not { } magnitude) return BuildFactoredProduct(nodeType, leftCoefficient, rightCoefficient, factor);
        return nodeType == ExpressionType.Subtract
            ? BuildFactoredProduct(ExpressionType.Subtract, rightCoefficient, leftCoefficient, magnitude)
            : BuildFactoredProduct(ExpressionType.Subtract, BuildNegation(leftCoefficient), rightCoefficient, magnitude);
    }

    /// <summary>
    /// The orientation of a subtracted factored product (F2), after the merges and the factoring of the canonicalization: every
    /// inert subtracted product holding exactly one ordinary sum among its factors, a sum that holds both an added and a subtracted
    /// term, becomes the added product of the opposite sum (<c>0 - (2 * (c + (0 - d)))</c> gives <c>2 * ((0 - c) + d)</c>).
    /// </summary>
    /// <param name="terms">The inert signed terms of a canonicalization; updated in place.</param>
    /// <remarks>
    /// <para>
    /// <b>Why.</b> The global factoring of a whole chain writes a group of residues that holds both signs as an added product of
    /// their sum (<c>-2*c + 2*d</c> gives <c>2 * ((0 - c) + d)</c>), the residues carrying the signs. A group factored on its own
    /// and then subtracted by its parent (<c>a - ((2*c) + (-2*d))</c>) gave the subtracted product <c>0 - (2 * (c + (0 - d)))</c>
    /// instead: the same value, another structure, chosen by the association (the factoring-sign residue of the <c>signs</c>
    /// campaign, 25.6 and 25.12). A subtracted product of a mixed sum is now rebuilt with the opposite sum, so the sign of such a
    /// term is carried by its residues whatever placement produced it: the inversion of the group by a parent (<c>N</c> of §25.5)
    /// gives a subtracted product, rebuilt into the same added product, so <c>ν ∘ N ∘ ν = ν ∘ N</c> holds for these terms.
    /// </para>
    /// <para>
    /// <b>Cancellation first.</b> A subtracted product whose identical term is added in the same sum cancels it before any
    /// orientation (the pairs are removed, exactly the cancellation of the grouping), and only the occurrences left are oriented:
    /// <c>q + t - t - t</c>, <c>q - t - t + t</c> collected flat and <c>q - t</c> give one structure, <c>q + t - t + t - t</c> gives
    /// <c>q</c>. Rebuilt first, a subtracted occurrence would no longer cancel its partner (the <c>knfsharedsum</c> regression).
    /// </para>
    /// <para>
    /// <b>Between levels.</b> The orientation rewrites the sum factor, and the factorings of a later level compare factors
    /// structurally (<see cref="FactorEqualityProbe"/>, which never equalizes opposite values). A subtracted group that a level
    /// orients and that a later level meets again added gives two products of opposite sum factors: <c>((q - t) - t) + t</c>
    /// collects <c>4 * (y - x)</c> and <c>2 * (x - y)</c>. They are related and merged right after this method by
    /// <see cref="MergeOppositeFactorProducts"/> (mission F3, §27), which gives the structure of <c>q - t</c>.
    /// </para>
    /// <para>
    /// <b>Scope.</b> Built-in type only (<see cref="StabilizesRebuiltForms"/>), terms already inert (pinned terms never reach this
    /// method), a product of ordinary multiplications whose single additive factor is an ordinary sum of an operator that does not
    /// throw (<see cref="CanonicalizesOperator"/>), with no <c>NaN</c> term. A sum whose terms are all added keeps the subtracted
    /// product (its opposite is a negated sum), and a product with two additive factors is left as it is (no factor is preferred).
    /// An added product with a negative coefficient is not oriented: measured, that rule added two multi-pass cases (nested#180,
    /// gen#1427). The opposite sum is the canonicalization of the opposite terms, and the product the canonical product of the
    /// factors (<see cref="BuildCanonicalProduct"/>): exact, since <c>-(m * s)</c> and <c>m * (-s)</c> are the same ring element on
    /// the integers and the same value on IEEE-754 numbers, the canonical <c>0 - t</c> taking only the signed-zero latitude every
    /// canonical sum takes.
    /// </para>
    /// <para>
    /// <b>Order and cost.</b> For each term: the bounded structural recognition first (only the right spine of a subtracted
    /// product, at most <see cref="OrientedProductFactors"/> nodes, never a left operand: <see cref="TryCollectCanonicalFactors"/>,
    /// so a shared multiplicative DAG is never unfolded, §24), then the cancellation test (a hash set of the added products,
    /// <see cref="FactorEqualityComparer"/>, every hit confirmed structurally), and only then the counted collection, the
    /// canonicalization of the opposite sum and the reconstruction (<see cref="TryOrientProduct"/>). The terms are inert (the
    /// canonicalization split the pinned ones before), so no effect analysis is needed here. The rebuilt term is added, so an
    /// enclosing canonicalization that collects it again only recognizes it.
    /// </para>
    /// </remarks>
    private void OrientNegativeFactoredProducts(List<(Expression Term, bool IsNegative)> terms)
    {
        if (t_factorOrientationDisabled || !StabilizesRebuiltForms) return;

        // The subtracted candidates first: only subtracted ordinary products are read, through their bounded right spine.
        List<(int Index, List<Expression> Factors, int SumIndex)>? candidates = null;
        for (int index = 0; index < terms.Count; index++)
        {
            (Expression term, bool isNegative) = terms[index];
            if (isNegative && TryFindSingleSumFactor(term, out List<Expression>? factors, out int sumIndex)) (candidates ??= []).Add((index, factors, sumIndex));
        }

        if (candidates is null) return;

        // A subtracted product whose identical term is added in the same sum cancels it first: each such pair is removed, exactly
        // the cancellation of the grouping (CollectUncancelledTerms cancels min(added, subtracted) structurally equal occurrences
        // of a product), done before the orientation so that the occurrences left after it are oriented as a lone occurrence is
        // (q + t - t - t gives what q - t gives). Rebuilt first, a subtracted occurrence would no longer cancel its partner.
        Dictionary<Expression, List<int>>? addedProducts = null;
        for (int index = 0; index < terms.Count; index++)
        {
            (Expression term, bool isNegative) = terms[index];
            if (isNegative || term is not BinaryExpression { NodeType: ExpressionType.Multiply }) continue;
            addedProducts ??= new Dictionary<Expression, List<int>>(FactorEqualityComparer.Instance);
            if (!addedProducts.TryGetValue(term, out List<int>? indices)) addedProducts.Add(term, indices = []);
            indices.Add(index);
        }

        bool[]? removed = null;
        foreach ((int index, List<Expression> factors, int sumIndex) in candidates)
        {
            if (addedProducts is not null && addedProducts.TryGetValue(terms[index].Term, out List<int>? partners) && partners.Count > 0)
            {
                removed ??= new bool[terms.Count];
                removed[index] = true;
                removed[partners[^1]] = true;
                partners.RemoveAt(partners.Count - 1);
                continue;
            }

            if (TryOrientProduct(factors, sumIndex, out Expression? rebuilt, out bool rebuiltIsNegative)) terms[index] = (rebuilt, rebuiltIsNegative);
        }

        if (removed is null) return;
        int kept = 0;
        for (int index = 0; index < terms.Count; index++)
        {
            if (!removed[index]) terms[kept++] = terms[index];
        }

        terms.RemoveRange(kept, terms.Count - kept);
    }

    /// <summary>
    /// Rebuilds a recognized factored product (F, <see cref="TryFindSingleSumFactor"/>) with the opposite of its sum factor: the
    /// collection and canonicalization of the opposite terms, then the canonical product.
    /// </summary>
    /// <param name="factors">The factors of the product; its sum factor is replaced when the product is rebuilt.</param>
    /// <param name="sumIndex">The index of the sum factor.</param>
    /// <param name="rebuilt">Receives the rebuilt term, or <see langword="null"/>.</param>
    /// <param name="isNegative">Receives whether the rebuilt term is subtracted (a canonical product that comes back negated).</param>
    /// <returns><see langword="false"/> when the sum is kept: its terms are all added (its opposite is a negated sum) or one is <c>NaN</c>.</returns>
    /// <remarks>
    /// Called only once the recognition and the effects of the term are decided, so a refused term never pays a collection or a
    /// canonicalization. The collection is counted (<see cref="CollectAdditiveTermsCounted"/>), and stops at the first <c>NaN</c>
    /// term before any canonicalization.
    /// </remarks>
    private bool TryOrientProduct(List<Expression> factors, int sumIndex, [NotNullWhen(true)] out Expression? rebuilt, out bool isNegative)
    {
        rebuilt = null;
        isNegative = false;
        var opposite = new List<(Expression Term, bool IsNegative)>();
        if (!CollectAdditiveTermsCounted(opposite, factors[sumIndex], true, rejectNaN: true)) return false;
        bool added = false;
        foreach ((_, bool oppositeIsNegative) in opposite) added |= !oppositeIsNegative;
        if (!added) return false;

        Expression sum = CanonicalizeAdditiveTerms(opposite, factors[sumIndex].Type, recordMetadata: false);
        if (sum is UnaryExpression) return false;

        factors[sumIndex] = sum;
        Expression product = BuildCanonicalProduct(factors, record: false);
        (rebuilt, isNegative) = product is UnaryExpression negation && IsOrdinaryUnaryNegate(negation) ? (negation.Operand, true) : (product, false);
        return true;
    }

    /// <summary>
    /// Collects the signed terms of an ordinary sum as <see cref="CollectAdditiveTerms"/> does, in the same order, iteratively and
    /// with one structural visit consumed per node crossed or collected (mission K/N/F, the new paths of N and F only).
    /// </summary>
    /// <param name="terms">Receives the terms.</param>
    /// <param name="expression">The sum.</param>
    /// <param name="isNegative">The sign of <paramref name="expression"/>.</param>
    /// <param name="rejectNaN">Whether a <c>NaN</c> term stops the collection.</param>
    /// <returns><see langword="false"/> when a <c>NaN</c> term stopped it.</returns>
    /// <remarks>
    /// <see cref="CollectAdditiveTerms"/> guards the stack but charges nothing; the sums N and F collect are prepared operands or
    /// results of the operation, already paid for by its visits, but their collection may be followed by a refusal and repeats at
    /// every negation or subtracted product, so it is charged here: an additive DAG costs its occurrences against the structural
    /// budget, and the operation is refused cleanly at the limit. The historical collections are unchanged.
    /// </remarks>
    private static bool CollectAdditiveTermsCounted(List<(Expression Term, bool IsNegative)> terms, Expression expression, bool isNegative, bool rejectNaN)
    {
        var pending = new Stack<(Expression Node, bool IsNegative)>();
        pending.Push((expression, isNegative));
        while (pending.Count > 0)
        {
            ExpressionResourceBudget.ConsumeStructuralVisit();
            (Expression node, bool negative) = pending.Pop();
            if (node is BinaryExpression { NodeType: ExpressionType.Add or ExpressionType.Subtract } binary && IsOrdinaryBinaryArithmetic(binary))
            {
                pending.Push((binary.Right, binary.NodeType == ExpressionType.Subtract ? !negative : negative));
                pending.Push((binary.Left, negative));
                continue;
            }

            if (node is UnaryExpression unary && IsOrdinaryUnaryNegate(unary))
            {
                pending.Push((unary.Operand, !negative));
                continue;
            }

            if (rejectNaN && IsNaNConstant(node)) return false;
            terms.Add((node, negative));
        }

        return true;
    }

    /// <summary>
    /// Whether <paramref name="term"/> is an ordinary product in the canonical shape holding exactly one ordinary sum of an operator
    /// that does not throw among its factors (F, <see cref="OrientNegativeFactoredProducts"/>).
    /// </summary>
    /// <param name="term">A term.</param>
    /// <param name="factors">Receives the factors (<see cref="TryCollectCanonicalFactors"/>), or <see langword="null"/>.</param>
    /// <param name="sumIndex">Receives the index of the sum among them, or <c>-1</c>.</param>
    /// <returns><see langword="true"/> for such a product.</returns>
    private static bool TryFindSingleSumFactor(Expression term, [NotNullWhen(true)] out List<Expression>? factors, out int sumIndex)
    {
        sumIndex = -1;
        factors = null;
        if (term is not BinaryExpression { NodeType: ExpressionType.Multiply } product || !IsOrdinaryBinaryArithmetic(product)) return false;

        // One ordinary sum among the factors of a canonical product (right-associated, at most OrientedProductFactors factors,
        // no product as a left operand): a bounded walk, so a shared multiplicative DAG is never unfolded (§24).
        if (!TryCollectCanonicalFactors(product, out List<Expression>? collected)) return false;
        for (int factor = 0; factor < collected.Count; factor++)
        {
            if (collected[factor] is not BinaryExpression { NodeType: ExpressionType.Add or ExpressionType.Subtract } candidate || !IsOrdinaryBinaryArithmetic(candidate)) continue;
            if (sumIndex >= 0 || !CanonicalizesOperator(candidate))
            {
                sumIndex = -1;
                return false;
            }

            sumIndex = factor;
        }

        if (sumIndex < 0) return false;
        factors = collected;
        return true;
    }

    /// <summary>
    /// The orientation of a negated factored product (F): <c>-(m * s)</c>, for a product <see cref="OrientNegativeFactoredProducts"/>
    /// rebuilds, gives the product of the opposite sum, the form the same product takes as a subtracted term of a sum.
    /// </summary>
    /// <param name="operand">The prepared operand of an ordinary <c>Negate</c> node.</param>
    /// <param name="oriented">Receives the product, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the negation is replaced by <paramref name="oriented"/>.</returns>
    /// <remarks>
    /// The negation and a subtracted term are one sign (<see cref="CollectAdditiveTerms"/>): without this, <c>-(2 * (c + (0 - d)))</c>
    /// at the root and <c>2 * ((0 - c) + d)</c> as a term would choose opposite representatives of one value. Inert operands only:
    /// a pinned factor is never reached (the product would not be inert).
    /// </remarks>
    private bool TryOrientNegatedProduct(Expression operand, [NotNullWhen(true)] out Expression? oriented)
    {
        oriented = null;
        if (t_factorOrientationDisabled || !StabilizesRebuiltForms) return false;

        // 1. The bounded structural recognition (the common negated product has no sum factor: nothing else is read).
        if (!TryFindSingleSumFactor(operand, out List<Expression>? factors, out int sumIndex)) return false;

        // 2. The effects, before anything is collected or canonicalized: a product that is not inert keeps its negation.
        if (!ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(operand))) return false;

        // 3 and 4. The collection and canonicalization of the opposite sum, then the reconstruction.
        if (!TryOrientProduct(factors, sumIndex, out Expression? rebuilt, out bool isNegative) || isNegative) return false;
        oriented = rebuilt;
        return true;
    }

    /// <summary>The largest number of factors of a product <see cref="OrientNegativeFactoredProducts"/> reads.</summary>
    private const int OrientedProductFactors = 8;

    /// <summary>
    /// Collects the factors of a product in the canonical shape <c>f0 * (f1 * (… * fn))</c>, at most
    /// <see cref="OrientedProductFactors"/> of them, without following any left operand.
    /// </summary>
    /// <param name="product">An ordinary product.</param>
    /// <param name="factors">Receives the factors in order, or <see langword="null"/>.</param>
    /// <returns><see langword="false"/> when the product is longer, or holds an ordinary product as a left operand.</returns>
    private static bool TryCollectCanonicalFactors(BinaryExpression product, [NotNullWhen(true)] out List<Expression>? factors)
    {
        factors = null;
        var collected = new List<Expression>(4);
        Expression node = product;
        while (node is BinaryExpression { NodeType: ExpressionType.Multiply } multiply && IsOrdinaryBinaryArithmetic(multiply))
        {
            if (multiply.Left is BinaryExpression { NodeType: ExpressionType.Multiply } || collected.Count == OrientedProductFactors - 1) return false;
            collected.Add(multiply.Left);
            node = multiply.Right;
        }

        collected.Add(node);
        factors = collected;
        return true;
    }

    /// <summary>
    /// Builds the negation of a prepared operand with the orientations of N and F: <see cref="BuildNegation"/>, unless the operand
    /// is a sum holding a subtracted term (<see cref="TryOrientNegatedSum"/>) or a factored product of a mixed sum
    /// (<see cref="TryOrientNegatedProduct"/>).
    /// </summary>
    /// <param name="operand">The operand, already prepared or finished.</param>
    /// <returns>The negation.</returns>
    /// <remarks>
    /// The rules that negate a prepared operand (<c>x * -1</c>, <c>-1 * x</c>, <c>x / -1</c>, <c>x * (-y)</c>, <c>(-x) / y</c>, a
    /// negated canonical product, a negated refused chain) return the negation they build without transforming it, so the
    /// finalization of the <c>Negate</c> node only saw it at the next call (§17.2): <c>-1 * (x - y)</c> gave
    /// <c>-(x + (0 - y))</c>, then <c>(0 - x) + y</c>. These construction sites take the same decision as the finalization.
    /// </remarks>
    private Expression BuildOrientedNegation(Expression operand)
    {
        if (TryFoldNegation(operand, out Expression? folded)) return folded;
        if (TryOrientNegatedSum(operand, out Expression? sum)) return sum;
        if (TryOrientNegatedProduct(operand, out Expression? product)) return product;
        if (TryCarrySignByCoefficient(operand, out Expression? carried)) return carried;
        return Expression.Negate(operand);
    }

    /// <summary>
    /// The orientation of a negated sum (N): the canonical sum of the opposite terms of <paramref name="operand"/>, when it is
    /// not itself a negated sum.
    /// </summary>
    /// <param name="operand">The prepared operand of an ordinary <c>Negate</c> node.</param>
    /// <param name="distributed">Receives the sum, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the negation is replaced by <paramref name="distributed"/>.</returns>
    /// <remarks>
    /// <para>
    /// <b>Why.</b> The canonicalization writes a sum whose terms are all subtracted as the negation of their sum
    /// (<see cref="IsNegatedSum"/>), and every other sum flat. A negation can however be built around a sum that holds an added
    /// term: <see cref="SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)"/> rewrites <c>(-q) - s</c> as
    /// <c>-(q + s)</c> whatever the signs of <c>s</c>, and a source may hold <c>-(x - y)</c>-like groups. When an additive parent
    /// collects that negation, it inverts its terms and the result is flat; at the root, or as the operand of a product, it stayed
    /// <c>-((0 - a) + …)</c>, while the same leaves associated otherwise gave the flat sum: the structure depended on the
    /// association (the negated-sum residue of the <c>signs</c> campaign, 25.6 and 25.12). The negation of such a sum is now
    /// finalized as its parent would collect it: the opposite terms, canonicalized. A sum whose opposite terms are all subtracted
    /// gives back the negation (<c>-(x + y)</c> stays), so the decision is the one <see cref="IsNegatedSum"/> takes for the same
    /// terms, wherever they come from.
    /// </para>
    /// <para>
    /// <b>Termination.</b> The result is the canonical form of the terms; it is never transformed again at this level, and the
    /// next call finds either a negation that this method keeps (its opposite terms are all subtracted) or a canonical sum. No
    /// rule builds a negation of a flat sum from a canonical sum, so no cycle can alternate the two forms.
    /// </para>
    /// <para>
    /// <b>Safety.</b> Built-in type only (<see cref="StabilizesRebuiltForms"/>), ordinary additive nodes of an operator that does
    /// not throw (<see cref="CanonicalizesOperator"/>, so never <see cref="decimal"/>), every term inert (no call, no observable
    /// read: nothing is moved across an evaluation) and no <c>NaN</c> term (left to the policy-dependent <c>NaN</c> fold, as
    /// <see cref="CanonicalizeReassociation"/> leaves it). <c>-(a + b)</c> and <c>(-a) + (-b)</c> are the same ring element on the
    /// integers and the same value on IEEE-754 numbers (negation is exact and rounding symmetric); the canonical <c>0 - t</c> of a
    /// subtracted term may change the sign of a zero, the latitude every canonical sum already takes. The walk is the collection
    /// of the canonicalization, charged as the canonicalization of a level.
    /// </para>
    /// </remarks>
    private bool TryOrientNegatedSum(Expression operand, [NotNullWhen(true)] out Expression? distributed)
    {
        distributed = null;
        if (t_negatedSumOrientationDisabled || !StabilizesRebuiltForms) return false;
        if (operand is not BinaryExpression { NodeType: ExpressionType.Add or ExpressionType.Subtract } sum
            || !CanCanonicalizeCommutativeBinary(sum)
            || !CanonicalizesOperator(sum))
        {
            return false;
        }

        // The terms of the operand, inverted: what an additive parent collects from the negation (counted, stopped at a NaN term).
        var terms = new List<(Expression Term, bool IsNegative)>();
        if (!CollectAdditiveTermsCounted(terms, sum, true, rejectNaN: true)) return false;

        // Mission DUAL: an inverted term whose admitted coefficient will carry its sign is added by the canonicalization
        // (-(q + (2 * s)) collects 0 - q and 0 - (2 * s), canonicalized as (0 - q) + (-2 * s)), so it counts as added here, and the
        // decision stays the one IsNegatedSum takes after the normalization (§29).
        bool added = false;
        foreach ((Expression term, bool isNegative) in terms) added |= !isNegative || CarriesDualSign(term);

        // Every term of the operand is added: the negation is the canonical negated sum, kept as it is before any effect analysis
        // (-(x + y), and -(1 + x), whose constant the canonicalization folds into -1 + (0 - x), a form no level builds from it).
        if (!added) return false;

        // The effects of every term, before the canonicalization: the first term that is not inert refuses the orientation.
        foreach ((Expression term, _) in terms)
        {
            if (!ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(term))) return false;
        }

        Expression result = CanonicalizeAdditiveTerms(terms, sum.Type, recordMetadata: false);
        if (result is UnaryExpression negation && IsOrdinaryUnaryNegate(negation)) return false;
        distributed = result;
        return true;
    }
}
