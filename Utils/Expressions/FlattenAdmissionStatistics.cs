using System.Collections.Generic;
using System.Linq.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// Why the admission of <see cref="ExpressionSimplifier"/>'s flatten rule refused a chain (see
/// <c>docs/expressions/SimplifierFlatten.md</c> §9). The first five are <em>local</em>: they belong to one crossed node or one
/// term and refuse every chain that crosses that node. The next four are <em>global</em>: they depend on the set of terms,
/// and refuse every chain that holds the terms involved.
/// </summary>
internal enum FlattenRefusalCause
{
    /// <summary>No refusal: the chain is linear.</summary>
    None = 0,

    /// <summary>Local: the type of the chain is not one of the flattened types.</summary>
    ChainType,

    /// <summary>Local: a crossed node is not an ordinary operator.</summary>
    Operator,

    /// <summary>Local: a term that is neither linear nor a call (a negation, a power, a division, a conversion, …).</summary>
    NonLinearTerm,

    /// <summary>Local: a call or an invocation term, the potential effect boundaries of a chain.</summary>
    CallTerm,

    /// <summary>Local: a crossed node with two constant operands.</summary>
    ConstantPair,

    /// <summary>Local: a subtraction whose right operand is crossed.</summary>
    SubtractedGroup,

    /// <summary>Global: a parameter occurs twice, as a term or as a factor.</summary>
    RepeatedParameter,

    /// <summary>Global: two constant coefficients have the same value.</summary>
    RepeatedCoefficient,

    /// <summary>Global: a constant coefficient equals a constant term.</summary>
    CoefficientEqualsConstant,

    /// <summary>Global: the chain holds a third constant term (a second one for a grouped quotient chain, §16).</summary>
    TooManyConstants,

    /// <summary>
    /// Global, grouped quotient chains only (docs/expressions/SimplifierFlatten.md §16): the chain holds no linear quotient. Every
    /// sub-chain holds none either.
    /// </summary>
    NoQuotient,

    /// <summary>
    /// An anchored chain (Flatten mission C2), refused by an instance of an explicit policy, whose audited rules may run
    /// outside the effect gate.
    /// </summary>
    AnchoredUnderPolicy,

    /// <summary>The root was recorded as refused by the walk of an enclosing chain of the same operation.</summary>
    KnownRefusal,
}

/// <summary>
/// Opt-in counters of the admission of <see cref="ExpressionSimplifier"/>'s flatten rule, for audits and benchmarks only
/// (<see cref="ExpressionSimplifier.AdmissionStatistics"/>, one instance per thread). Data only: the admission updates the
/// fields when an instance is installed, and does nothing else when none is.
/// </summary>
internal sealed class FlattenAdmissionStatistics
{
    /// <summary>The number of chain roots offered to the admission of the built-in type.</summary>
    public long Admissions;

    /// <summary>The number of linear chain roots admitted.</summary>
    public long Accepted;

    /// <summary>The number of anchored chain roots admitted (Flatten mission C2).</summary>
    public long Anchored;

    /// <summary>The number of anchored chains simplified by one canonicalization.</summary>
    public long AnchoredCanonicalizations;

    /// <summary>The number of anchored chains whose prepared anchor sent them to the level by level fallback.</summary>
    public long AnchoredFallbacks;

    /// <summary>The number of spine chain roots admitted (mission C3b).</summary>
    public long Spine;

    /// <summary>The number of walks of the spine test, each after a linear refusal for a repetition (mission C3b).</summary>
    public long SpineWalks;

    /// <summary>The number of spine tests answered by the table of known spine refusals, without any walk.</summary>
    public long KnownSpineRefusals;

    /// <summary>The number of levels of admitted spine chains finalized one by one above their linear sub-chain.</summary>
    public long SpineLevels;

    /// <summary>The number of spine refusals per cause, indexed by <see cref="FlattenSpineRefusalCause"/>.</summary>
    public long[] SpineCauses = new long[(int)FlattenSpineRefusalCause.TooManyConstants + 1];

    /// <summary>The number of factorable chain roots admitted (mission C3c).</summary>
    public long Factorable;

    /// <summary>The number of walks of the factorable test, each after a linear refusal (mission C3c).</summary>
    public long FactorableWalks;

    /// <summary>The number of factorable tests answered by the table of known factorable refusals, without any walk (review of #746).</summary>
    public long KnownFactorableRefusals;

    /// <summary>The number of factorable chains simplified by the global factoring.</summary>
    public long FactorableChains;

    /// <summary>
    /// The number of results of refused chain boundaries tested as factorable chains (mission C3c, consistency of the level and
    /// whole-chain factoring: <c>ExpressionSimplifier.FinishRefusedChain</c>).
    /// </summary>
    public long BoundaryTests;

    /// <summary>The number of those results that were factorable chains, canonicalized by the global factoring.</summary>
    public long BoundaryFactorings;

    /// <summary>
    /// The number of refused boundary results whose right spine was searched for a factorable suffix (mission M4,
    /// <c>ExpressionSimplifier.FinishRefusedSuffix</c>): one per result that is neither linear nor factorable as a whole.
    /// </summary>
    public long SuffixSearches;

    /// <summary>The number of candidate suffixes tested as linear, then factorable, chains (at most one per search and round).</summary>
    public long SuffixTests;

    /// <summary>The number of factorable suffixes whose global factoring changed their terms, and whose prefix levels were run again.</summary>
    public long SuffixFactorings;

    /// <summary>The number of spine nodes of a prefix run again on top of a factored suffix.</summary>
    public long SuffixPrefixLevels;

    /// <summary>
    /// The number of refused boundary results whose right spine was searched for a binary factoring pair (mission B,
    /// <c>ExpressionSimplifier.FinishRefusedBinaryPair</c>): one per result that no whole-chain or suffix factoring changed.
    /// </summary>
    public long BinarySearches;

    /// <summary>The number of spine nodes whose pair passed the structural pre-test and were transformed again.</summary>
    public long BinaryCandidates;

    /// <summary>The number of candidate nodes whose new treatment changed them, and whose prefix levels were run again.</summary>
    public long BinaryFinishings;

    /// <summary>The number of spine nodes of a prefix run again on top of a finished binary pair.</summary>
    public long BinaryPrefixLevels;

    /// <summary>
    /// The number of product occurrences visited by the factorable product test (<c>IsFactorableProduct</c>) before it
    /// returned or handed the term to the test over distinct nodes (mission "multiplicative DAG resource bounds", §24).
    /// </summary>
    public long ProductOccurrences;

    /// <summary>The number of terms the factorable product test decided over their distinct product nodes (more product occurrences than the plain walk visits).</summary>
    public long SharedProductTests;

    /// <summary>The number of distinct product nodes visited by those tests.</summary>
    public long SharedProductNodes;

    /// <summary>The number of ordinary product nodes expanded by the multiplicative factor collection (<c>CollectMultiplicativeFactors</c>), one structural visit each.</summary>
    public long CollectedProducts;

    /// <summary>
    /// The number of multiplicative chain roots (<c>Multiply</c>/<c>Divide</c>) offered to the multiplicative admission (mission
    /// FLATTEN-MULT-GLOBAL, docs/expressions/SimplifierFlatten.md §37). Counted apart from <see cref="Admissions"/>, which keeps
    /// counting the additive roots only.
    /// </summary>
    public long MultiplicativeAdmissions;

    /// <summary>
    /// The admissions of a factored coefficient of added terms (K and the constant calls of gen#402, one bounded walk per factoring,
    /// mission FLATTEN-SUBCACHE-FINAL-R16).
    /// </summary>
    public long CoefficientAdmissions;

    /// <summary>The nodes the coefficient admissions visited, at most <c>2 * FinishedCoefficientTerms</c> per admission.</summary>
    public long CoefficientAdmissionVisits;

    /// <summary>The coefficient admissions that admitted their coefficient.</summary>
    public long CoefficientAdmitted;

    /// <summary>The admitted coefficients holding an inert call of constant arguments (gen#402).</summary>
    public long CoefficientConstantCallAdmissions;

    /// <summary>The admitted coefficients holding a small inert composite term (mission M1, KM).</summary>
    public long CoefficientCompositeAdmissions;

    /// <summary>
    /// The nodes the single walk of a factored coefficient visited beyond its K decision (mission M1, L-19): the scan for a negation or a
    /// second constant that the former uncharged walks did, and the whole walk of a coefficient that is not a sum of added terms.
    /// </summary>
    public long CoefficientScanVisits;

    /// <summary>
    /// The factored coefficients whose common factors mission M2 (H) searched where the historical K left them to the next call (a
    /// composite coefficient, merged monomials, or a small coefficient K does not decide).
    /// </summary>
    public long CoefficientCompletions;

    /// <summary>
    /// The factored coefficients whose completion by mission M2 (H), or pair merge, gave a numeric multiple of one sum, a factor of the
    /// whole product the enclosing chain factors with its own: the historical form was kept (review R9 of #745).
    /// </summary>
    public long CoefficientCompletionsWithdrawn;

    /// <summary>The root products of refused chains given back the completion withdrawn from their coefficient (review R9 of #745).</summary>
    public long CoefficientCompletionsRestored;

    /// <summary>The common divisors of the coefficients of a whole chain offered to the global factoring (mission M2, phase D).</summary>
    public long CoefficientDivisors;

    /// <summary>The K coefficients whose terms c * (sum) and the other terms of the coefficient c were merged (mission M2, phase H).</summary>
    public long CoefficientSumPairMerges;

    /// <summary>The sum factors recognized in a refused boundary result from their dispersed terms (mission M2, phase E).</summary>
    public long DispersedSumFactorings;

    /// <summary>The number of multiplicative chain roots admitted.</summary>
    public long MultiplicativeAccepted;

    /// <summary>The number of multiplicative chain roots refused by a walk.</summary>
    public long MultiplicativeRefused;

    /// <summary>The number of multiplicative chain roots refused by one lookup in the table of known multiplicative refusals.</summary>
    public long MultiplicativeKnownRefusals;

    /// <summary>The number of nodes the multiplicative walks recorded as refused.</summary>
    public long MultiplicativeRecordedRefusals;

    /// <summary>The number of nodes examined by the multiplicative admission walks (one structural visit each).</summary>
    public long MultiplicativeWalkVisits;

    /// <summary>The number of admitted multiplicative chains whose normalization declined (a constant overflow), left to the levels.</summary>
    public long MultiplicativeDeclined;

    /// <summary>The number of powers distributed by the multiplicative normalization (a power of a product, of a quotient or of a power).</summary>
    public long MultiplicativeDistributions;

    /// <summary>The number of grouped quotient chain roots admitted (docs/expressions/SimplifierFlatten.md §16).</summary>
    public long GroupedQuotient;

    /// <summary>The number of walks of the grouped-quotient test, each after a linear refusal for a subtracted group.</summary>
    public long GroupedWalks;

    /// <summary>The number of grouped-quotient tests answered by the table of known grouped refusals, without any walk.</summary>
    public long KnownGroupedRefusals;

    /// <summary>The number of grouped-quotient refusals per cause, indexed by <see cref="FlattenRefusalCause"/>.</summary>
    public long[] GroupedCauses = new long[(int)FlattenRefusalCause.KnownRefusal + 1];

    /// <summary>The number of grouped quotient chains simplified by one canonicalization.</summary>
    public long GroupedChains;

    /// <summary>The number of grouped quotient chains whose prepared terms sent them to the level by level fallback.</summary>
    public long GroupedFallbacks;

    /// <summary>The number of groups of identical monomials merged by the additive canonicalization (mission C3c, phase A).</summary>
    public long MonomialGroups;

    /// <summary>The number of terms those groups held.</summary>
    public long MergedTerms;

    /// <summary>The number of rounds of the common-factor search (mission C3c, phase B).</summary>
    public long FactoringRounds;

    /// <summary>The number of common factors (or coefficients) factored out.</summary>
    public long CommonFactorings;

    /// <summary>The number of factors indexed or compared by the common-factor search.</summary>
    public long FactorComparisons;

    /// <summary>The number of walks of a chain (admissions not answered by the table of known refusals).</summary>
    public long Walks;

    /// <summary>The number of crossed nodes visited by the walks.</summary>
    public long NodesExamined;

    /// <summary>The number of crossed nodes visited to record proven refusals.</summary>
    public long RecordingVisits;

    /// <summary>The number of crossed nodes recorded as proven refusals.</summary>
    public long RecordedRefusals;

    /// <summary>The number of admissions answered by the table of known refusals, without any walk.</summary>
    public long KnownRefusals;

    /// <summary>Mission FLATTEN-SUBCACHE: the monomials the global factoring built (a decomposition, or a reused analysis).</summary>
    public long MonomialAnalyses;

    /// <summary>Mission FLATTEN-SUBCACHE: the multiplicity queries of the factoring (a base looked up in the factors of a monomial).</summary>
    public long MultiplicityQueries;

    /// <summary>Mission FLATTEN-SUBCACHE: the factors those queries examined.</summary>
    public long MultiplicityVisits;

    /// <summary>Mission FLATTEN-SUBCACHE: the factor lists of monomials expanded for their quotients (R7).</summary>
    public long QuotientExpansions;

    /// <summary>Mission FLATTEN-SUBCACHE (R8): the comparisons of canonical keys of atomic factors.</summary>
    public long AtomicKeyComparisons;

    /// <summary>Mission FLATTEN-SUBCACHE (R8): the comparisons of atomic factors whose keys are equal.</summary>
    public long AtomicStructuralComparisons;

    /// <summary>Mission FLATTEN-POWER (L-16b): the raw fractional or symbolic powers a raw walk admitted as atomic factors.</summary>
    public long RawPowerAdmissions;

    /// <summary>Mission FLATTEN-POWER (L-16b): the comparisons of bases of powers whose signatures and keys are equal.</summary>
    public long PowerBaseComparisons;

    /// <summary>Mission FLATTEN-POWER (L-16b): the groups of factors of one base merged into one power.</summary>
    public long PowerBaseMerges;

    /// <summary>
    /// Review of #742 (R2): the classifications of the factors of a form by base (one run of the merges of a form holding a mergeable
    /// power); one per form.
    /// </summary>
    public long PowerMergeClassifications;

    /// <summary>Review of #742 (C7): the merge runs whose results were offered once more to the equal atomic factors and the pair rules.</summary>
    public long PowerMergeReintegrations;

    /// <summary>Review of #742 (R1): the nodes the walk of the exponents of the merged groups visited, the sums included.</summary>
    public long ExponentTermVisits;

    /// <summary>Review of #742 (R1): the linear terms the walk of the exponents collected (none after the first term that is not linear).</summary>
    public long ExponentLinearTerms;

    /// <summary>Review of #742 (R1): the exponent sums canonicalized once as a linear chain.</summary>
    public long ExponentLinearSums;

    /// <summary>Review of #742 (R4): the groups kept apart because their exponent sum would fold constants beyond <c>2^53</c>.</summary>
    public long ExponentExactnessRefusals;

    /// <summary>Review of #742 (R1): the groups kept apart because the walk of their exponents exceeded its node bound.</summary>
    public long ExponentWalkRefusals;

    /// <summary>Mission FLATTEN-MULT-GROUPS: the atomic factors whose fits to the selective pair rules were computed.</summary>
    public long PairClassifications;

    /// <summary>Mission FLATTEN-MULT-GROUPS: the atomic factors that fit a slot of at least one selective pair rule.</summary>
    public long PairCandidates;

    /// <summary>Mission FLATTEN-MULT-GROUPS: the pairs of candidates examined (their fits intersected), each charged one structural visit.</summary>
    public long PairExaminations;

    /// <summary>Review of #741 (R4): the entries of the partner lists read to find the candidates sharing a rule, each charged one structural visit.</summary>
    public long PairPartnerVisits;

    /// <summary>Mission FLATTEN-MULT-GROUPS: the pairs dispatched to the rules that fit both of their factors.</summary>
    public long PairAttempts;

    /// <summary>Mission FLATTEN-MULT-GROUPS: the pairs a rule transformed and whose result entered the normal form.</summary>
    public long PairApplied;

    /// <summary>Mission FLATTEN-MULT-GROUPS: the rule results refused (not admissible, special, or no progress).</summary>
    public long PairRejected;

    /// <summary>Mission FLATTEN-MULT-GROUPS: the normal forms whose pairs reached <c>MultiplicativePairMaxAttempts</c>.</summary>
    public long PairBoundReached;

    /// <summary>Mission M2b (A2): the composite power bases analyzed for occurrences dispersed in their chain.</summary>
    public long CompositeBaseCandidates;

    /// <summary>Mission M2b (A2): the atomic parts of a composite base compared with the atomic factors of the chain, each charged one structural visit.</summary>
    public long CompositeBaseComparisons;

    /// <summary>Mission M2b (A2): the occurrences of a composite base rebuilt from the factors of the chain.</summary>
    public long CompositeBaseRecognitions;

    /// <summary>Mission M2b (A2): the rebuilt occurrences no power group took, given back to their factors.</summary>
    public long CompositeBaseRestorations;

    /// <summary>Mission M2b (A3): the factorable chains admitted with a linear quotient beside a composite quotient.</summary>
    public long LinearQuotientAdmissions;

    /// <summary>Mission M2b (A3): the chains whose every quotient is linear, refused by the factorable family (left to the quotient families).</summary>
    public long LinearQuotientRefusals;

    /// <summary>Mission M2b (A4): the factorable chains admitted with an integer power of a sum.</summary>
    public long SumPowerAdmissions;

    /// <summary>Mission M2b (A4): the chains holding a sum factor but no power of a sum, refused by the factorable family as before.</summary>
    public long SumFactorRefusals;

    /// <summary>Mission M2b (A4): the factorable chains canonicalized while holding an integer power of a sum.</summary>
    public long SumPowerChains;

    /// <summary>Flatten C1: the linear chains whose common coefficient divisor was factored out.</summary>
    public long LinearChainDivisors;

    /// <summary>Mission M4: the polynomial chains admitted because they split.</summary>
    public long PolynomialFactorings;
    /// <summary>The number of refusals per cause, indexed by <see cref="FlattenRefusalCause"/>.</summary>
    public long[] Causes = new long[(int)FlattenRefusalCause.KnownRefusal + 1];

    /// <summary>
    /// When not <see langword="null"/>, every crossed node a walk visits is added to it, so that
    /// <see cref="NodesExamined"/> minus its count is the number of repeated examinations.
    /// </summary>
    public HashSet<Expression>? DistinctNodes;

    /// <summary>
    /// Audits only: when <see langword="true"/>, every anchored chain takes the level by level fallback of the flatten rule,
    /// whatever its prepared anchor, so that the fallback can be compared with the historical treatment on any chain.
    /// </summary>
    public bool ForceAnchoredFallback;

    /// <summary>
    /// Audits only: when <see langword="true"/>, every grouped quotient chain takes the level by level fallback of the flatten
    /// rule, whatever its prepared terms, so that the fallback can be compared with the historical treatment on any chain.
    /// </summary>
    public bool ForceGroupedFallback;
}
