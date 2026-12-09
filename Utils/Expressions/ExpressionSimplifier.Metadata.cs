using System.Collections.Generic;
using System.Linq.Expressions;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// What a canonicalization of <see cref="ExpressionSimplifier"/> may assume about an expression it receives (mission C3a, see
/// <c>docs/expressions/SimplifierFlatten.md</c> §14). The states are ordered by strength; a weaker state is always a correct
/// answer, so a state that cannot be proven is <see cref="Unknown"/>.
/// </summary>
internal enum CanonicalizationState : byte
{
    /// <summary>Nothing is known about the transformations that may still apply to the expression.</summary>
    Unknown = 0,

    /// <summary>
    /// The expression is the result of the engine's treatment of a node by this simplifier instance: the rules and the
    /// finalization of that node have run to their end. This is not a fixed point: simplifying the result again, or a parent
    /// rewriting it, may still change it.
    /// </summary>
    LocallySimplified = 1,

    /// <summary>
    /// Simplifying the expression again with this simplifier instance gives a structurally equal expression
    /// (<c>S(e) = e</c>, compared by <see cref="ExpressionComparer.StructuralEqualsRaw(Expression?, Expression?)"/>). Proven, in
    /// this version, for the leaves the built-in simplifier never rewrites only: parameters and constants.
    /// </summary>
    Canonical = 2,
}

/// <summary>
/// The enriched description of a term handed to a canonicalization (mission C3a): the term itself, its raw structural hash
/// (<see cref="ExpressionComparer.StructuralHashRaw(Expression?)"/>), its canonical-order key under the current lexical scopes
/// and its canonicalization state. Data only.
/// </summary>
/// <param name="Expression">The term.</param>
/// <param name="StructuralHash">
/// Its raw structural hash: two structurally equal terms have the same hash; two terms with the same hash are not
/// necessarily equal, so a hash match must be confirmed by <see cref="ExpressionComparer.StructuralEqualsRaw(Expression?, Expression?)"/>.
/// </param>
/// <param name="Key">Its canonical-order key, built under the lexical scopes enclosing the canonicalization.</param>
/// <param name="State">What this simplifier instance may assume about further simplifications of the term.</param>
internal readonly record struct SimplifiedExpressionInfo(
    Expression Expression,
    int StructuralHash,
    ExpressionCanonicalOrder.KeyNode Key,
    CanonicalizationState State);

/// <summary>
/// Opt-in counters of the metadata reuse of one thread (mission C3a): audits, tests and benchmarks only. Every counter
/// counts calls of the metadata accessors of <see cref="ExpressionSimplifier"/> made while the instance is installed.
/// </summary>
internal sealed class SimplificationMetadataStatistics
{
    /// <summary>Raw structural hashes computed by a walk.</summary>
    public long HashComputations;

    /// <summary>Raw structural hashes read back from the operation's table.</summary>
    public long HashReuses;

    /// <summary>Canonical-order keys built by a walk.</summary>
    public long KeyBuilds;

    /// <summary>Canonical-order keys read back from the operation's table.</summary>
    public long KeyReuses;

    /// <summary>Comparisons made by a factor equality probe of the factoring rules.</summary>
    public long ProbeComparisons;

    /// <summary>Probe comparisons the comparer's fast path decided, without simplifying any operand.</summary>
    public long ProbeFastPathDecisions;

    /// <summary>Simplifications requested from the comparer (<c>SimplifyForComparisonInSession</c>), nested ones included.</summary>
    public long ComparerSimplifications;

    /// <summary>Comparer simplifications answered by the comparison memo or the observed comparison memo.</summary>
    public long ComparerMemoHits;

    /// <summary>Additive canonicalizations (<c>CanonicalizeAdditiveTerms</c> calls).</summary>
    public long AdditiveCanonicalizations;

    /// <summary>Comparisons of a product of one sum factor with the reference of a group (mission F3).</summary>
    public long OppositeFactorComparisons;

    /// <summary>Groups of products of opposite sum factors merged (mission F3).</summary>
    public long OppositeFactorMerges;

    /// <summary>Authorizations asked of the <c>NaN</c> fold (<c>CanAbsorbIntoNaN</c>, mission NAN).</summary>
    public long NaNFoldDecisions;

    /// <summary><c>NaN</c> fold authorizations answered by a recorded refusal, without analysis (mission NAN).</summary>
    public long NaNRefusalRecordHits;

    /// <summary>Behavior analyses run by the <c>NaN</c> fold (mission NAN), the mathematical walk excluded.</summary>
    public long NaNFoldAnalyses;

    /// <summary>Mathematical walks run by the <c>NaN</c> fold (mission NAN).</summary>
    public long NaNMathematicalWalks;

    /// <summary>Subtracted products whose sign the dual convention moved into their coefficient (mission DUAL).</summary>
    public long DualNormalizedTerms;

    /// <summary>Subtracted terms the dual convention examined and kept (no admitted direct coefficient, mission DUAL).</summary>
    public long DualKeptTerms;

    /// <summary>
    /// Canonicalizations whose dual convention was suspended because the operation can run user code (review P1.2 of mission
    /// DUAL, <c>ExpressionResourceBudget.UserCodeReachable</c>).
    /// </summary>
    public long DualSuspensions;

    /// <summary>
    /// Walks of an input made to decide whether an operation can run user code (<c>ExpressionUserCodeReach</c>, review of mission
    /// DUAL): at most one per input of an operation chain that owns a decision.
    /// </summary>
    public long UserCodeReachScans;

    /// <summary>
    /// Objects those walks expanded: the distinct nodes and the auxiliary objects (member bindings, element initializers, switch cases,
    /// catch blocks) of the inputs, each once per walk.
    /// </summary>
    public long UserCodeReachVisits;

    /// <summary>
    /// Structural comparisons of rule candidates made under the algebraic policy (mission OCE-I,
    /// <c>ExpressionComparer.RuleCandidatesEqualAfterSimplification</c> in a simplification).
    /// </summary>
    public long AlgebraicComparisons;

    /// <summary>
    /// Structural comparisons of rule candidates made under the historical policy (mission OCE-I: the rules of an operation of the
    /// public comparer, its preliminary simplification). The public final comparisons are not counted here.
    /// </summary>
    public long HistoricalRuleComparisons;

    /// <summary>Pairs of nodes the algebraic relation refused because of a reflection or type object foreign to the runtime (OCE-I).</summary>
    public long ForeignMetadataRefusals;

    /// <summary>
    /// Rule comparisons of two references to one candidate that the algebraic identity fast path did not decide (OCE-I: a derived
    /// simplifier, or foreign metadata in the input), left to the structural walk.
    /// </summary>
    public long IdentityFastPathDeclined;

    /// <summary>
    /// Resolutions of the computed type of a node (<c>ExpressionUserCodeReach.TypeReadRisk</c>, OCE-I review P9), by the classification
    /// walk and by the algebraic relation.
    /// </summary>
    public long TypeReadRiskCalls;

    /// <summary>Nodes those resolutions inspected along the chains the framework computes types from (OCE-I review P9).</summary>
    public long TypeReadRiskSteps;

    /// <summary>
    /// Decisions inspected by the two searches of <c>UserCodeDecision.Resolve</c> along a chain of linked user-code decisions (OCE-I
    /// review P10): the search of the answers already known, then the search of the own inputs. Not counted: the recording of the answer
    /// on the chain (<c>Record</c>) and the separate search of <c>IsKnownPossible</c>. The bound of 2d + 2 per new category set is a bound
    /// of these instrumented steps; the whole resolution stays O(d), with at most three passes over a chain of depth d.
    /// </summary>
    public long DecisionChainSteps;

    /// <summary>
    /// Binary sums of two products with opposite admitted direct coefficients factored by <c>AdditionOfEqualsElements</c> (mission
    /// SIGN-P1): <c>(-c * u) + (c * v)</c> giving <c>c * (v - u)</c>.
    /// </summary>
    public long OppositeCoefficientFactorings;

    /// <summary>
    /// Pairs of opposite admitted coefficients recognized and left to the historical rules because the operation can run user code
    /// (mission SIGN-P1, <c>ExpressionResourceBudget.UserCodeReachable</c>).
    /// </summary>
    public long OppositeCoefficientSuspensions;

    /// <summary>
    /// Coefficient pairs of a binary factoring admitted by the extraction of a further common factor (mission SIGN-P3,
    /// <c>TryExtractCoefficientFactor</c>): at least one ordinary product, at most 32 counted nodes, one inert arithmetic type.
    /// </summary>
    public long CoefficientExtractionAttempts;

    /// <summary>Admitted pairs whose factoring rule found a further common factor, extracted in the same call (mission SIGN-P3).</summary>
    public long CoefficientExtractions;

    /// <summary>Admitted pairs whose factoring rule ran and found no common factor; the coefficient is built as before (mission SIGN-P3).</summary>
    public long CoefficientExtractionRefusals;

    /// <summary>Admitted pairs left as built because the operation can run user code (mission SIGN-P3).</summary>
    public long CoefficientExtractionSuspensions;

    /// <summary>
    /// Coefficient pairs refused by the domain of the extraction (mission SIGN-P3 review R4): no ordinary product, or two types
    /// that are not one inert arithmetic type.
    /// </summary>
    public long CoefficientExtractionDomainRefusals;

    /// <summary>
    /// Coefficient pairs refused by the bounded walk (mission SIGN-P3 review R2/R4): more than 32 nodes, or a node the walk does not
    /// count (a conversion, a conditional, a member, an instance or foreign call, an extension).
    /// </summary>
    public long CoefficientExtractionSizeRefusals;

    /// <summary>Admitted pairs of opposite sum factors left to F3 (mission SIGN-P3 review R4).</summary>
    public long CoefficientExtractionF3Refusals;

    /// <summary>
    /// Nodes visited by the admission walk of the extraction (mission SIGN-P3 review R4), each also consumed as a structural visit
    /// of the operation.
    /// </summary>
    public long CoefficientExtractionAdmissionVisits;

    /// <summary>
    /// The deepest nesting of independent simplifications started inside running extractions (mission SIGN-P3 review R3): an
    /// extraction whose comparison simplifies a candidate that reaches another extraction, and so on.
    /// </summary>
    public long CoefficientExtractionMaxAlternation;

    /// <summary>Negations of products with an admitted coefficient absorbed into it (mission SIGN-QC, C2).</summary>
    public long NegatedProductsAbsorbed;

    /// <summary>Absorptions left as built because the operation can run user code (mission SIGN-QC).</summary>
    public long NegatedProductSuspensions;

    /// <summary>Floating-point quotients whose sign was moved to an admitted coefficient or outside (mission SIGN-QC, Q).</summary>
    public long QuotientSignNormalizations;

    /// <summary>Quotient normalizations left as built because the operation can run user code (mission SIGN-QC).</summary>
    public long QuotientSignSuspensions;
}

public partial class ExpressionSimplifier
{
    /// <summary>The opt-in metadata counters of this thread (<see cref="MetadataStatistics"/>).</summary>
    [System.ThreadStatic]
    private static SimplificationMetadataStatistics? t_metadataStatistics;

    /// <summary>
    /// Gets or sets the metadata counters of this thread: audits and benchmarks only. While <see langword="null"/> (the
    /// default), the accessors read this field once per call and record nothing.
    /// </summary>
    internal static SimplificationMetadataStatistics? MetadataStatistics
    {
        get => t_metadataStatistics;
        set => t_metadataStatistics = value;
    }

    /// <summary>
    /// Describes <paramref name="term"/> for a canonicalization running under <paramref name="scopes"/>: its hash, key and
    /// state, each read back from the operation's table when a canonicalization of the running public operation already
    /// computed it, otherwise computed once and stored.
    /// </summary>
    /// <param name="term">A prepared term.</param>
    /// <param name="scopes">The lexical scope snapshot of the canonicalization (<see cref="CaptureLexicalScopeSnapshot"/>).</param>
    /// <returns>The description.</returns>
    internal SimplifiedExpressionInfo DescribeTerm(Expression term, ParameterExpression[][] scopes)
        => new(term, GetStructuralHash(term), GetCanonicalKey(term, scopes), GetCanonicalizationState(term));

    /// <summary>
    /// Gets the raw structural hash of <paramref name="expression"/> (<see cref="ExpressionComparer.StructuralHashRaw(Expression?)"/>),
    /// reusing the value a canonicalization of the running public operation already computed for the same node.
    /// </summary>
    /// <param name="expression">The node.</param>
    /// <param name="record">Whether a computed hash is stored for the next canonicalizations (see <see cref="CanonicalizeAdditiveTerms"/>).</param>
    /// <returns>Its raw structural hash.</returns>
    /// <remarks>
    /// The raw hash is a function of the node alone, so the reuse is exact (see <see cref="ExpressionMetadataTable"/>). Outside
    /// an operation (direct calls from tests) nothing is stored.
    /// </remarks>
    internal static int GetStructuralHash(Expression expression, bool record = true)
    {
        SimplificationMetadataStatistics? statistics = t_metadataStatistics;
        ExpressionResourceBudget.Session? session = ExpressionResourceBudget.ActiveSession;
        if (session?.SimplificationMetadata is { } table && table.TryGetValue(expression, out ExpressionMetadataTable.Entry entry) && entry.HasHash)
        {
            if (statistics is not null) statistics.HashReuses++;
            return entry.Hash;
        }

        int hash = ExpressionComparer.StructuralHashRaw(expression);
        if (statistics is not null) statistics.HashComputations++;
        if (record && session is not null) (session.SimplificationMetadata ??= new ExpressionMetadataTable()).SetHash(expression, hash);
        return hash;
    }

    /// <summary>
    /// Gets the canonical-order key of <paramref name="expression"/> under <paramref name="scopes"/>
    /// (<see cref="ExpressionCanonicalOrder.BuildKeyFromSnapshot(Expression?, ParameterExpression[][])"/>), reusing the key a
    /// canonicalization of the running public operation already built for the same node under the same scope frames.
    /// </summary>
    /// <param name="expression">The node.</param>
    /// <param name="scopes">The lexical scope snapshot of the canonicalization.</param>
    /// <param name="record">Whether a built key is stored for the next canonicalizations (see <see cref="CanonicalizeAdditiveTerms"/>).</param>
    /// <returns>Its key.</returns>
    /// <remarks>
    /// A key depends on the enclosing scopes, so a stored key is reused only under the same frames
    /// (<see cref="ExpressionMetadataTable.SameScopes"/>); a node shared by two lexical contexts is keyed once per context,
    /// the latest key replacing the previous one. The reused key is the very instance built before, which is the key a new
    /// build would give: keys are immutable and compare by value (an identical instance only shortcuts the comparison).
    /// </remarks>
    internal static ExpressionCanonicalOrder.KeyNode GetCanonicalKey(Expression expression, ParameterExpression[][] scopes, bool record = true)
    {
        SimplificationMetadataStatistics? statistics = t_metadataStatistics;
        ExpressionResourceBudget.Session? session = ExpressionResourceBudget.ActiveSession;
        if (session?.SimplificationMetadata is { } table
            && table.TryGetValue(expression, out ExpressionMetadataTable.Entry entry)
            && entry.Key is { } stored
            && ExpressionMetadataTable.SameScopes(entry.KeyScopes!, scopes))
        {
            if (statistics is not null) statistics.KeyReuses++;
            return stored;
        }

        ExpressionCanonicalOrder.KeyNode key = ExpressionCanonicalOrder.BuildKeyFromSnapshot(expression, scopes);
        if (statistics is not null) statistics.KeyBuilds++;
        if (record && session is not null) (session.SimplificationMetadata ??= new ExpressionMetadataTable()).SetKey(expression, key, scopes);
        return key;
    }

    /// <summary>Gets the canonical-order keys of <paramref name="expressions"/>, in order, through <see cref="GetCanonicalKey"/>.</summary>
    /// <param name="expressions">The nodes (the arguments of a function-like term).</param>
    /// <param name="scopes">The lexical scope snapshot of the canonicalization.</param>
    /// <param name="record">Whether built keys are stored.</param>
    /// <returns>Their keys; an empty array for no node.</returns>
    /// <remarks>
    /// Equal to <see cref="ExpressionCanonicalOrder.BuildKeysFromSnapshot(IReadOnlyList{Expression}, ParameterExpression[][])"/>,
    /// which builds every key from the same snapshot with its own label numbering, as one build per node does.
    /// </remarks>
    private static ExpressionCanonicalOrder.KeyNode[] GetCanonicalKeys(IReadOnlyList<Expression> expressions, ParameterExpression[][] scopes, bool record)
    {
        if (expressions.Count == 0) return [];
        var keys = new ExpressionCanonicalOrder.KeyNode[expressions.Count];
        for (int i = 0; i < keys.Length; i++) keys[i] = GetCanonicalKey(expressions[i], scopes, record);
        return keys;
    }

    /// <summary>
    /// Gets what this instance may assume about further simplifications of <paramref name="expression"/>
    /// (<see cref="CanonicalizationState"/>): <see cref="CanonicalizationState.Canonical"/> for a leaf of the built-in type,
    /// otherwise the state this very instance recorded for the node during the running public operation, otherwise
    /// <see cref="CanonicalizationState.Unknown"/>.
    /// </summary>
    /// <param name="expression">The node.</param>
    /// <returns>Its state.</returns>
    /// <remarks>
    /// <para>
    /// <b>Leaves.</b> The built-in simplifier has no rule on a parameter or a constant, its finalization returns a structurally
    /// equal node and the <c>NaN</c> fold only rewrites binary nodes, so <c>S(e) = e</c> holds for them under every policy. A
    /// derived simplifier may declare rules on them: its leaves stay <see cref="CanonicalizationState.Unknown"/>.
    /// </para>
    /// <para>
    /// <b>Recorded states.</b> A state is the claim of the instance that recorded it (<see cref="RecordLocallySimplified"/>),
    /// under its own rules and policy: another instance, even of the same policy, reads <see cref="CanonicalizationState.Unknown"/>.
    /// Equal hashes of two successive results never make a state stronger.
    /// </para>
    /// </remarks>
    internal CanonicalizationState GetCanonicalizationState(Expression expression)
    {
        if (expression is ParameterExpression or ConstantExpression && GetType() == typeof(ExpressionSimplifier)) return CanonicalizationState.Canonical;
        return ExpressionResourceBudget.ActiveSession?.SimplificationMetadata is { } table
            && table.TryGetValue(expression, out ExpressionMetadataTable.Entry entry)
            && ReferenceEquals(entry.StateOwner, this)
                ? entry.State
                : CanonicalizationState.Unknown;
    }

    /// <summary>
    /// Records that <paramref name="expression"/> is the result of this instance's treatment of a node
    /// (<see cref="CanonicalizationState.LocallySimplified"/>), unless a stronger state is already known for it. The state
    /// is recorded only in a table the operation already holds (a canonicalization of the operation created it): creating a
    /// table for a state no canonicalization may read would cost every simple simplification an allocation. A state that is
    /// not recorded reads <see cref="CanonicalizationState.Unknown"/>, which is always a correct answer.
    /// </summary>
    /// <param name="expression">A result of <see cref="PrepareExpression"/> of this instance.</param>
    private void RecordLocallySimplified(Expression expression)
    {
        if (expression is ParameterExpression or ConstantExpression || ExpressionResourceBudget.ActiveSession is not { } session) return;
        if (session.SimplificationMetadata is not { } table) return;
        if (table.TryGetValue(expression, out ExpressionMetadataTable.Entry entry) && ReferenceEquals(entry.StateOwner, this) && entry.State >= CanonicalizationState.LocallySimplified) return;
        table.SetState(expression, CanonicalizationState.LocallySimplified, this);
    }
}
