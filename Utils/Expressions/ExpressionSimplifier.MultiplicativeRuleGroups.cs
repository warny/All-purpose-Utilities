using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// Mission FLATTEN-MULT-GROUPS (see <c>docs/expressions/SimplifierFlatten.md</c> §40): the multiplicative chains holding inert raw calls
/// are normalized globally, and the signature rules of the multiplicative group that read two distant factors (the trigonometric pairs
/// of <c>ExpressionSimplifier.INumber.cs</c>) are applied to the pairs of atomic factors the declarations preselect, instead of being
/// met only when the binary tree happens to make the two factors the operands of one node.
/// </summary>
/// <remarks>
/// <para>
/// <b>L-16.</b> A raw call refused the whole chain (<see cref="WalkMultiplicativeTree"/>), so a right comb
/// <c>x1 * (x2 * (… * ((x0 ** 2) * Sin(z))))</c> was simplified level by level: each level prepared its suffix, then
/// <see cref="MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)"/> compared <c>x(k)</c> with that suffix, and the
/// comparison simplified the suffix again in its own session, whose levels did the same: <c>T(n) = 2 T(n - 1) + C(n)</c> whenever the
/// comparison memos could not reuse the suffix (the power escapes P15, the call P9). The chain is now admitted, each call prepared once
/// in source order, and no factor is ever compared with a rebuilt suffix.
/// </para>
/// <para>
/// <b>Rules.</b> The roles of the rules of the group are split by their declarations (<see cref="ExpressionTransformer.FlattenPairRules"/>):
/// the generic rules (an unconstrained operand: equal bases, units, negations, coefficients, nested quotients) are covered by the normal
/// form; the selective rules (both operands narrowed by a declared signature) are offered the pairs of atomic factors that fit their
/// slots, with the orientation the Flatten engine gives each factor. A pair whose factors fit no common rule costs no comparison.
/// </para>
/// </remarks>
public partial class ExpressionSimplifier
{
    /// <summary>
    /// The largest number of dispatches of pairs (one per compatible orientation) to the selective rules for one normal form, a strict bound
    /// checked before each dispatch: a group whose initial pairs need more gets none, the factors added by results stop at it.
    /// </summary>
    internal const int MultiplicativePairMaxAttempts = 256;

    /// <summary>
    /// The largest number of pairs of candidates examined (candidates sharing a rule, their orientations checked) for one normal form, each
    /// charged one structural visit, a strict bound checked before each examination: past it in the first pass the group gets no pair, in
    /// the offer of the results' factors the search stops. Reached only by more than 256 candidates sharing a rule two by two.
    /// </summary>
    internal const int MultiplicativePairMaxExaminations = 1 << 16;

    /// <summary>Backing field of <see cref="MultiplicativeCallGroupsDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_multiplicativeCallGroupsDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the treatment of mission FLATTEN-MULT-GROUPS is off: a raw call refuses its multiplicative
    /// chain and no pair rule is applied to the atomic factors of a normal form, the engine of <c>master</c> <c>53ca4948</c>. Audits and
    /// tests only (harness <c>S5_REFERENCE_SWITCH</c>); <see langword="false"/> by default.
    /// </summary>
    internal static bool MultiplicativeCallGroupsDisabled
    {
        get => t_multiplicativeCallGroupsDisabled;
        set => t_multiplicativeCallGroupsDisabled = value;
    }

    /// <summary>
    /// Whether the raw multiplicative chain rooted at <paramref name="root"/> may hold inert raw calls: the treatment is on and the
    /// preselection of the group's rules is complete (every rule of its buckets is generic or selective), so no rule a call could
    /// take part in is lost when the chain is normalized instead of simplified level by level.
    /// </summary>
    /// <param name="root">The raw root of a multiplicative chain.</param>
    /// <returns><see langword="true"/> when raw calls are admissible leaves.</returns>
    private bool AdmitsRawCalls(Expression root)
        => !t_multiplicativeCallGroupsDisabled && FlattenPairRulesOf(root) is { IsComplete: true };

    /// <summary>One atomic factor of a normal form offered to the pair rules, with the fits of its slots.</summary>
    /// <param name="Index">Its position in <see cref="MultiplicativeNormalForm.Atomics"/>.</param>
    /// <param name="DirectLeft">The selective rules of the direct operator whose left slot it fits.</param>
    /// <param name="DirectRight">The selective rules of the direct operator whose right slot it fits.</param>
    /// <param name="InverseLeft">The selective rules of the inverse operator whose left slot it fits.</param>
    /// <param name="InverseRight">The selective rules of the inverse operator whose right slot it fits.</param>
    private readonly record struct PairCandidate(int Index, ulong DirectLeft, ulong DirectRight, ulong InverseLeft, ulong InverseRight);

    /// <summary>
    /// Merges the equal atomic factors of <paramref name="form"/> (<see cref="MergeAtomicFactors"/>), then applies the selective rules of
    /// the group of <paramref name="root"/> to the pairs of its atomic factors (<see cref="ApplyPairRules"/>).
    /// </summary>
    /// <param name="root">The root of the chain (the source or the boundary), which identifies the group.</param>
    /// <param name="form">The analyzed chain.</param>
    /// <returns>What <see cref="MergeAtomicFactors"/> returned for the factors before the pair rules.</returns>
    private bool MergeAndPairAtomicFactors(Expression root, MultiplicativeNormalForm form)
    {
        bool complete = MergeAtomicFactors(form);
        if (ApplyPairRules(root, form)) MergeAtomicFactors(form);
        return complete;
    }

    /// <summary>
    /// Applies the selective rules of the multiplicative group to the pairs of atomic factors of <paramref name="form"/> (phase G of the
    /// mission): each factor's fits are computed once (<see cref="ExpressionTransformer.FlattenPairFit"/>, the parameter checks of the
    /// dispatch); a pair is dispatched only when a rule fits both, as the binary node the orientations give; a rule's result replaces
    /// exactly the occurrences it consumed and is analyzed into the form, its own atomic factors offered in turn.
    /// </summary>
    /// <param name="root">The root of the chain.</param>
    /// <param name="form">The analyzed chain, equal atomic factors merged.</param>
    /// <returns><see langword="true"/> when a rule applied (the atomic factors changed).</returns>
    /// <remarks>
    /// <para>
    /// <b>Orientations.</b> Two direct factors <c>f</c>, <c>g</c> (source order) are offered as <c>f * g</c>; a direct <c>f</c> and an
    /// inverted <c>g</c> as <c>f / g</c>, whichever comes first; two inverted ones as <c>f * g</c> in the denominator (the result is
    /// inverted). No relation of inversion is declared here: the operators are the group's own.
    /// </para>
    /// <para>
    /// <b>Multiplicities.</b> A pair consumes <c>m</c> occurrences of each factor, the smaller of their exponents on the sides involved,
    /// and the result enters the form raised to <c>m</c> (an integer power of a product or quotient is the product or quotient of the
    /// powers, §37.6): <c>Sin(x) ** 2 / Cos(x)</c> gives <c>Sin(x) * Tan(x)</c>, the remaining <c>Sin(x)</c> kept. No exponent is ever
    /// developed into occurrences.
    /// </para>
    /// <para>
    /// <b>Progress.</b> A result is kept only when it is admissible (a normal form of its own: parameters, admitted constants and inert
    /// atomic factors) and holds fewer atomic occurrences than the two it consumes (<see cref="PairResultMakesProgress"/>), so the total
    /// atomic multiplicity strictly decreases at each application and the applications end.
    /// </para>
    /// <para>
    /// <b>Bounds (review of #741, R1 and R3).</b> At most <see cref="MultiplicativePairMaxAttempts"/> dispatches and
    /// <see cref="MultiplicativePairMaxExaminations"/> examinations (only of candidates sharing a rule, R4) per form, each bound checked
    /// before every dispatch or examination, each examination charged one structural visit. The search is all or nothing: when a bound
    /// interrupts it, the form is restored as it was before the first pair (<see cref="PairSnapshot"/>), so a group too large for the
    /// bounds is left whole. A fit that could not be decided without user code excludes the factor (R2).
    /// </para>
    /// <para>
    /// <b>Order.</b> Deterministic and the one the next call meets: the candidates in canonical order (<see cref="OrderCanonically"/>,
    /// ties in the order of the form), then the results in the order they were produced, each against the earlier ones that share a rule
    /// with it, in increasing order, the rules in plan order (the dispatch's own). With the all-or-nothing search, the next call takes the
    /// same decision on the factors this one leaves.
    /// </para>
    /// </remarks>
    private bool ApplyPairRules(Expression root, MultiplicativeNormalForm form)
    {
        List<(Expression Factor, long Up, long Down)> atomics = form.Atomics;
        // A special atomic constant (an operand prepared into a zero, an infinity or a NaN) fits no narrowed slot and stays as it is; the
        // pairs of the other factors are applied before FinishSpecialProduct folds it, as the next call would apply them.
        if (t_multiplicativeCallGroupsDisabled || atomics.Count < 2) return false;
        if (FlattenPairRulesOf(root) is not { IsComplete: true, HasSelectiveRules: true } rules) return false;

        FlattenAdmissionStatistics? statistics = t_admissionStatistics;
        bool cancels = !t_multiplicativeCancellationDisabled;
        var candidates = new List<PairCandidate>();
        for (int i = 0; i < atomics.Count; i++)
        {
            // A special constant is never netted: 0 / 0 is NaN, not 1 (gen#1362, found by the campaign); FinishSpecialProduct folds
            // every occurrence of it.
            if (cancels && atomics[i].Factor is not ConstantExpression)
            {
                (long up, long down) = Net(atomics[i].Up, atomics[i].Down, cancels: true);
                atomics[i] = (atomics[i].Factor, up, down);
            }

            if (Classify(rules, i) is { } candidate) candidates.Add(candidate);
        }

        if (candidates.Count < 2) return false;

        // R3 (review of #741): the candidates are offered in their canonical order (ties in the order of the form), the order in which the
        // next call meets the factors the reconstruction leaves; and the search is all or nothing: when a bound interrupts it, the form is
        // restored as it was before the first pair. The same factors in the same order give the same decision at the next call, so a
        // search interrupted at the bound cannot leave a pair to the next call (an interrupted search used to reach Tan(z) only at the
        // second call), and a search that completes has examined every pair the next call would examine.
        OrderCanonically(candidates, atomics);
        PairSnapshot snapshot = PairSnapshot.Capture(form);

        // R4: the candidates are indexed by the slots they fit, so a candidate is examined only against the earlier ones that share a rule
        // with it (a sine is never examined against a sine). The partners of the later factor, for each operator: Multiply(earlier, later)
        // for two factors of one orientation, Divide(earlier, later) and Divide(later, earlier) otherwise.
        var index = new PairIndex(rules, statistics);
        var partners = new List<int>();
        bool applied = false, interrupted = false;
        int attempts = 0, examinations = 0;
        for (int later = 0; later < candidates.Count && !interrupted; later++)
        {
            PairCandidate current = candidates[later];
            index.CollectPartners(current, partners);
            foreach (int earlier in partners)
            {
                // D5 of the review: a factor entirely consumed has no orientation left, so it is never examined (no dispatch could follow);
                // once the current factor is consumed, its remaining partners are skipped.
                if (IsConsumed(atomics, current)) break;
                if (IsConsumed(atomics, candidates[earlier])) continue;

                // R1: the bounds are checked before every examination and, in TryApplyPair, before every dispatch.
                if (!Examine(ref examinations, statistics))
                {
                    interrupted = true;
                    break;
                }

                if (TryApplyPair(rules, form, candidates, candidates[earlier], current, ref attempts, ref interrupted)) applied = true;
                if (interrupted) break;
            }

            index.Register(current, later);
        }

        if (interrupted)
        {
            if (statistics is not null) statistics.PairBoundReached++;
            snapshot.Restore(form);
            return false;
        }

        if (applied)
        {
            // The consumed factors are removed once, in order.
            atomics.RemoveAll(static atomic => atomic.Up == 0 && atomic.Down == 0);
        }

        return applied;

        // The fits of the atomic factor at the given position; null when it fits no slot of any selective rule, or when a fit could not be
        // decided without user code (R2: such a factor is never paired).
        PairCandidate? Classify(ExpressionTransformer.FlattenPairRules pairRules, int position)
            => ClassifyPairCandidate(pairRules, atomics[position].Factor, position, statistics);
    }

    /// <summary>The fits of one atomic factor (see <see cref="ApplyPairRules"/>).</summary>
    /// <param name="rules">The preselection of the group.</param>
    /// <param name="factor">The atomic factor.</param>
    /// <param name="position">Its position in <see cref="MultiplicativeNormalForm.Atomics"/>.</param>
    /// <param name="statistics">The opt-in counters, or <see langword="null"/>.</param>
    /// <returns>The candidate, or <see langword="null"/> when the factor fits no slot or its fit is undetermined.</returns>
    private PairCandidate? ClassifyPairCandidate(ExpressionTransformer.FlattenPairRules rules, Expression factor, int position, FlattenAdmissionStatistics? statistics)
    {
        if (statistics is not null) statistics.PairClassifications++;
        bool undetermined = false;
        ulong directLeft = FlattenPairFit(rules, factor, rules.Direct, 0, ref undetermined);
        ulong directRight = FlattenPairFit(rules, factor, rules.Direct, 1, ref undetermined);
        ulong inverseLeft = FlattenPairFit(rules, factor, rules.Inverse, 0, ref undetermined);
        ulong inverseRight = FlattenPairFit(rules, factor, rules.Inverse, 1, ref undetermined);
        if (undetermined || (directLeft | directRight | inverseLeft | inverseRight) == 0) return null;
        if (statistics is not null) statistics.PairCandidates++;
        return new PairCandidate(position, directLeft, directRight, inverseLeft, inverseRight);
    }

    /// <summary>
    /// Sorts the candidates by the canonical key of their factor (<see cref="GetCanonicalKey"/>), ties in the order of the form: the order
    /// of the factors the reconstruction gives (the canonical products), so the next call offers them in the same order (R3).
    /// </summary>
    /// <param name="candidates">The candidates, sorted in place.</param>
    /// <param name="atomics">The atomic factors of the form.</param>
    /// <remarks>The keys and their comparisons consume the structural budget; a resource failure inside the sort is restored as is.</remarks>
    private static void OrderCanonically(List<PairCandidate> candidates, List<(Expression Factor, long Up, long Down)> atomics)
    {
        ParameterExpression[][] scopes = CaptureLexicalScopeSnapshot();
        var keys = new ExpressionCanonicalOrder.KeyNode[candidates.Count];
        for (int i = 0; i < candidates.Count; i++) keys[i] = GetCanonicalKey(atomics[candidates[i].Index].Factor, scopes, record: false);
        int[] order = new int[candidates.Count];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        try
        {
            Array.Sort(order, (x, y) =>
            {
                int compared = keys[x].CompareTo(keys[y]);
                return compared != 0 ? compared : candidates[x].Index.CompareTo(candidates[y].Index);
            });
        }
        catch (InvalidOperationException exception) when (exception.InnerException is ExpressionResourceLimitException or InsufficientExecutionStackException)
        {
            // The framework's sort wraps a comparer exception: the resource failure is restored.
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
        }

        var sorted = new PairCandidate[order.Length];
        for (int i = 0; i < order.Length; i++) sorted[i] = candidates[order[i]];
        candidates.Clear();
        candidates.AddRange(sorted);
    }

    /// <summary>
    /// The state of a normal form the pair rules may change (atomic factors, parameter exponents, coefficients, sign), captured before the
    /// first pair so that an interrupted search leaves the form as it was (R3 of the review of #741).
    /// </summary>
    private sealed class PairSnapshot
    {
        /// <summary>The atomic factors.</summary>
        private readonly (Expression Factor, long Up, long Down)[] _atomics;

        /// <summary>The parameters.</summary>
        private readonly ParameterExpression[] _bases;

        /// <summary>The direct exponents.</summary>
        private readonly long[] _direct;

        /// <summary>The inverted exponents.</summary>
        private readonly long[] _inverse;

        /// <summary>The coefficients and the sign.</summary>
        private readonly (double Direct, double Inverse, bool Negated) _scalars;

        /// <summary>Initializes a snapshot.</summary>
        /// <param name="form">The form.</param>
        private PairSnapshot(MultiplicativeNormalForm form)
        {
            _atomics = [.. form.Atomics];
            _bases = [.. form.Bases];
            _direct = [.. form.DirectExponents];
            _inverse = [.. form.InverseExponents];
            _scalars = (form.DirectCoefficient, form.InverseCoefficient, form.Negated);
        }

        /// <summary>Captures the state of <paramref name="form"/>.</summary>
        /// <param name="form">The form.</param>
        /// <returns>The snapshot.</returns>
        public static PairSnapshot Capture(MultiplicativeNormalForm form)
        {
            ExpressionResourceBudget.ConsumeStructuralVisit();
            return new PairSnapshot(form);
        }

        /// <summary>Restores <paramref name="form"/> to the captured state (the index of the parameters rebuilt by reference).</summary>
        /// <param name="form">The form.</param>
        public void Restore(MultiplicativeNormalForm form)
        {
            form.Atomics.Clear();
            form.Atomics.AddRange(_atomics);
            form.Bases.Clear();
            form.Bases.AddRange(_bases);
            form.DirectExponents.Clear();
            form.DirectExponents.AddRange(_direct);
            form.InverseExponents.Clear();
            form.InverseExponents.AddRange(_inverse);
            form.Index.Clear();
            for (int i = 0; i < _bases.Length; i++) form.Index[_bases[i]] = i;
            (form.DirectCoefficient, form.InverseCoefficient, form.Negated) = _scalars;
        }
    }

    /// <summary>Whether every occurrence of the factor of <paramref name="candidate"/> was consumed by a pair.</summary>
    /// <param name="atomics">The atomic factors of the form.</param>
    /// <param name="candidate">The candidate.</param>
    /// <returns><see langword="true"/> when no occurrence is left on either side.</returns>
    private static bool IsConsumed(List<(Expression Factor, long Up, long Down)> atomics, PairCandidate candidate)
        => atomics[candidate.Index].Up == 0 && atomics[candidate.Index].Down == 0;

    /// <summary>
    /// Counts one examination of a pair of candidates (J1: one structural visit, dispatched or not), unless the bound
    /// <see cref="MultiplicativePairMaxExaminations"/> is reached.
    /// </summary>
    /// <param name="examinations">The examinations of the form so far.</param>
    /// <param name="statistics">The opt-in counters, or <see langword="null"/>.</param>
    /// <returns><see langword="false"/> when the bound is reached (nothing counted).</returns>
    private static bool Examine(ref int examinations, FlattenAdmissionStatistics? statistics)
    {
        if (examinations >= MultiplicativePairMaxExaminations) return false;
        examinations++;
        ExpressionResourceBudget.ConsumeStructuralVisit();
        if (statistics is not null) statistics.PairExaminations++;
        return true;
    }

    /// <summary>
    /// The selective rules that fit one orientation of a pair, and the binary node it gives: two factors of one orientation as
    /// <c>first op second</c> with the direct operator (the result inverted when both are inverted), a direct and an inverted one with the
    /// inverse operator, the direct one on the left.
    /// </summary>
    /// <param name="rules">The preselection of the group.</param>
    /// <param name="atomics">The atomic factors of the form.</param>
    /// <param name="first">The earlier factor.</param>
    /// <param name="second">The later factor.</param>
    /// <param name="orientation">0 direct-direct, 1 direct-inverse, 2 inverse-direct, 3 inverse-inverse.</param>
    /// <param name="operation">Receives the operator.</param>
    /// <param name="left">Receives the left operand.</param>
    /// <param name="right">Receives the right operand.</param>
    /// <returns>The mask of the rules that fit, 0 when a side has no occurrence left or no rule fits.</returns>
    private static ulong OrientationFit(ExpressionTransformer.FlattenPairRules rules, List<(Expression Factor, long Up, long Down)> atomics, PairCandidate first, PairCandidate second, int orientation, out ExpressionType operation, out PairCandidate left, out PairCandidate right)
    {
        bool firstInverted = orientation >= 2, secondInverted = (orientation & 1) != 0;
        if (firstInverted == secondInverted)
        {
            (operation, left, right) = (rules.Direct, first, second);
        }
        else
        {
            operation = rules.Inverse;
            (left, right) = firstInverted ? (second, first) : (first, second);
        }

        long firstCount = firstInverted ? atomics[first.Index].Down : atomics[first.Index].Up;
        long secondCount = secondInverted ? atomics[second.Index].Down : atomics[second.Index].Up;
        if (firstCount == 0 || secondCount == 0) return 0;
        return operation == rules.Direct ? left.DirectLeft & right.DirectRight : left.InverseLeft & right.InverseRight;
    }

    /// <summary>
    /// The candidates already examined, indexed by the slots of the selective rules they fit (R4 of the review of #741): one list of
    /// positions in the candidate list per rule and slot, filled in order, so the partners of a new candidate are found without walking
    /// the candidates that share no rule with it.
    /// </summary>
    private sealed class PairIndex
    {
        /// <summary>The candidates fitting the left slot of each selective rule of the direct operator.</summary>
        private readonly List<int>?[] _directLeft;

        /// <summary>The candidates fitting the left slot of each selective rule of the inverse operator.</summary>
        private readonly List<int>?[] _inverseLeft;

        /// <summary>The candidates fitting the right slot of each selective rule of the inverse operator.</summary>
        private readonly List<int>?[] _inverseRight;

        /// <summary>A mark per candidate position, to collect each partner once.</summary>
        private readonly List<int> _marks = [];

        /// <summary>The current mark.</summary>
        private int _mark;

        /// <summary>The opt-in counters, or <see langword="null"/>.</summary>
        private readonly FlattenAdmissionStatistics? _statistics;

        /// <summary>Initializes an empty index for the rules of a group.</summary>
        /// <param name="rules">The preselection of the group.</param>
        /// <param name="statistics">The opt-in counters, or <see langword="null"/>.</param>
        public PairIndex(ExpressionTransformer.FlattenPairRules rules, FlattenAdmissionStatistics? statistics)
        {
            _statistics = statistics;
            _directLeft = new List<int>?[rules.SelectiveDirect.Length];
            _inverseLeft = new List<int>?[rules.SelectiveInverse.Length];
            _inverseRight = new List<int>?[rules.SelectiveInverse.Length];
        }

        /// <summary>Registers a candidate after it was examined, under every slot it fits.</summary>
        /// <param name="candidate">The candidate.</param>
        /// <param name="position">Its position in the candidate list.</param>
        public void Register(PairCandidate candidate, int position)
        {
            Add(_directLeft, candidate.DirectLeft, position);
            Add(_inverseLeft, candidate.InverseLeft, position);
            Add(_inverseRight, candidate.InverseRight, position);
            while (_marks.Count <= position) _marks.Add(0);
        }

        /// <summary>
        /// Collects, in increasing order and once each, the registered candidates that share a rule with <paramref name="candidate"/> in an
        /// arrangement the pairs use: earlier on the left of the direct operator and the candidate on its right, or the two on the two sides
        /// of the inverse operator.
        /// </summary>
        /// <param name="candidate">The later candidate.</param>
        /// <param name="partners">Receives the positions.</param>
        public void CollectPartners(PairCandidate candidate, List<int> partners)
        {
            partners.Clear();
            _mark++;
            Collect(_directLeft, candidate.DirectRight, partners);
            Collect(_inverseLeft, candidate.InverseRight, partners);
            Collect(_inverseRight, candidate.InverseLeft, partners);
            partners.Sort();
        }

        /// <summary>Adds a position to the list of every rule of <paramref name="mask"/>.</summary>
        /// <param name="lists">The lists of one slot.</param>
        /// <param name="mask">The rules the candidate fits in that slot.</param>
        /// <param name="position">The position.</param>
        private static void Add(List<int>?[] lists, ulong mask, int position)
        {
            for (; mask != 0; mask &= mask - 1)
            {
                int rule = System.Numerics.BitOperations.TrailingZeroCount(mask);
                (lists[rule] ??= []).Add(position);
            }
        }

        /// <summary>Collects the unmarked positions of the lists of every rule of <paramref name="mask"/>.</summary>
        /// <param name="lists">The lists of one slot.</param>
        /// <param name="mask">The rules whose opposite slot the later candidate fits.</param>
        /// <param name="partners">The collected positions.</param>
        private void Collect(List<int>?[] lists, ulong mask, List<int> partners)
        {
            for (; mask != 0; mask &= mask - 1)
            {
                if (lists[System.Numerics.BitOperations.TrailingZeroCount(mask)] is not { } list) continue;
                foreach (int position in list)
                {
                    ExpressionResourceBudget.ConsumeStructuralVisit();
                    if (_statistics is not null) _statistics.PairPartnerVisits++;
                    if (_marks[position] == _mark) continue;
                    _marks[position] = _mark;
                    partners.Add(position);
                }
            }
        }
    }

    /// <summary>
    /// Offers one pair of atomic factors to the selective rules in each orientation both factors still have occurrences of; applies the
    /// first result that makes progress (see <see cref="ApplyPairRules"/>).
    /// </summary>
    /// <param name="rules">The preselection of the group.</param>
    /// <param name="form">The analyzed chain.</param>
    /// <param name="candidates">The candidates, to which the atomic factors of a result are appended.</param>
    /// <param name="first">The earlier factor.</param>
    /// <param name="second">The later factor.</param>
    /// <param name="attempts">The number of pairs dispatched so far for the form.</param>
    /// <param name="interrupted">Set when a dispatch was due while <paramref name="attempts"/> had reached the bound (R1).</param>
    /// <returns><see langword="true"/> when a rule applied.</returns>
    private bool TryApplyPair(ExpressionTransformer.FlattenPairRules rules, MultiplicativeNormalForm form, List<PairCandidate> candidates, PairCandidate first, PairCandidate second, ref int attempts, ref bool interrupted)
    {
        List<(Expression Factor, long Up, long Down)> atomics = form.Atomics;
        bool applied = false;

        // The four orientations, in a fixed order: direct-direct, direct-inverse, inverse-direct, inverse-inverse.
        for (int orientation = 0; orientation < 4; orientation++)
        {
            bool firstInverted = orientation >= 2, secondInverted = (orientation & 1) != 0;
            ulong fit = OrientationFit(rules, atomics, first, second, orientation, out ExpressionType operation, out PairCandidate left, out PairCandidate right);
            if (fit == 0) continue;
            long firstCount = firstInverted ? atomics[first.Index].Down : atomics[first.Index].Up;
            long secondCount = secondInverted ? atomics[second.Index].Down : atomics[second.Index].Up;

            // R1: the bound is checked immediately before each dispatch, so at most MultiplicativePairMaxAttempts dispatches are made per
            // form; an orientation no rule fits is never counted.
            if (attempts >= MultiplicativePairMaxAttempts)
            {
                interrupted = true;
                return applied;
            }

            attempts++;
            FlattenAdmissionStatistics? statistics = t_admissionStatistics;
            if (statistics is not null) statistics.PairAttempts++;
            if (!TryApplyFlattenPairRules(rules, operation, atomics[left.Index].Factor, atomics[right.Index].Factor, fit, out Expression? result)) continue;

            long consumed = Math.Min(firstCount, secondCount);
            long exponent = firstInverted && secondInverted ? -consumed : consumed;
            if (!TryMergePairResult(form, result!, exponent, consumed, out int added))
            {
                if (statistics is not null) statistics.PairRejected++;
                continue;
            }

            if (statistics is not null) statistics.PairApplied++;
            Consume(first.Index, firstInverted, consumed);
            Consume(second.Index, secondInverted, consumed);
            applied = true;

            // Only the factors the result added are classified and offered (G6).
            for (int position = atomics.Count - added; position < atomics.Count; position++)
            {
                if (ClassifyPairCandidate(rules, atomics[position].Factor, position, statistics) is { } candidate) candidates.Add(candidate);
            }
        }

        return applied;

        // Removes occurrences of one side of an atomic factor.
        void Consume(int position, bool inverted, long count)
        {
            (Expression factor, long up, long down) = atomics[position];
            atomics[position] = inverted ? (factor, up, down - count) : (factor, up - count, down);
        }
    }

    /// <summary>
    /// The progress condition of the pair rules (G7 of the mission, G14 of its review): a result raised to the number of pairs consumed
    /// may hold fewer atomic occurrences than the two factors it replaces, never as many or more, so the total atomic multiplicity of the
    /// form strictly decreases at each application and the applications end.
    /// </summary>
    /// <param name="occurrences">The atomic occurrences of the result (the sum of its atomic exponents).</param>
    /// <param name="consumed">The occurrences consumed from each factor of the pair.</param>
    /// <returns><see langword="true"/> when the result makes progress.</returns>
    internal static bool PairResultMakesProgress(long occurrences, long consumed) => occurrences < 2 * consumed;

    /// <summary>
    /// Analyzes the result of a pair rule raised to <paramref name="exponent"/> into a form of its own and, when it makes progress, adds it
    /// to <paramref name="form"/>: its coefficients, sign, parameters and atomic factors.
    /// </summary>
    /// <param name="form">The analyzed chain.</param>
    /// <param name="result">The rule's result (its operands were prepared; the rule built it, as at a level).</param>
    /// <param name="exponent">The signed exponent of the result (the number of pairs consumed, negative in the denominator).</param>
    /// <param name="consumed">The number of occurrences consumed from each factor of the pair.</param>
    /// <param name="added">Receives the number of atomic factors appended to <paramref name="form"/>.</param>
    /// <returns><see langword="false"/> when the result is not admissible, holds a special constant or coefficient, or holds at least as
    /// many atomic occurrences as the pair (no progress): the pair is then kept.</returns>
    private bool TryMergePairResult(MultiplicativeNormalForm form, Expression result, long exponent, long consumed, out int added)
    {
        added = 0;
        var part = new MultiplicativeNormalForm();
        if (!AccumulateMultiplicativeFactor(result, exponent, part, prepared: true) || part.HoldsSpecialConstant || HasSpecialCoefficient(part)) return false;

        long occurrences = 0;
        foreach ((Expression _, long up, long down) in part.Atomics)
        {
            occurrences += up + down;
            if (!PairResultMakesProgress(occurrences, consumed)) return false;
        }

        for (int i = 0; i < part.Bases.Count; i++)
        {
            if (part.DirectExponents[i] > 0) form.Add(part.Bases[i], part.DirectExponents[i]);
            if (part.InverseExponents[i] > 0) form.Add(part.Bases[i], -part.InverseExponents[i]);
        }

        form.DirectCoefficient *= part.DirectCoefficient;
        form.InverseCoefficient *= part.InverseCoefficient;
        form.Negated ^= part.Negated;
        form.Atomics.AddRange(part.Atomics);
        added = part.Atomics.Count;
        return true;
    }
}
