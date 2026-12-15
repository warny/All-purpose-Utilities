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
    /// <summary>The largest number of pairs dispatched to the selective rules for one normal form; past it the factors stay apart.</summary>
    internal const int MultiplicativePairMaxAttempts = 256;

    /// <summary>
    /// The largest number of pairs of candidates examined (their fits intersected) for one normal form, each charged one structural
    /// visit; past it the factors stay apart. Reached only by more than 362 candidates (atomic factors fitting a slot of a selective rule).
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
    /// atomic factors) and holds fewer atomic occurrences than the two it consumes, so the total atomic multiplicity strictly decreases at
    /// each application and the loop ends; at most <see cref="MultiplicativePairMaxAttempts"/> pairs are dispatched and
    /// <see cref="MultiplicativePairMaxExaminations"/> examined, each examination charged one structural visit. A pair is offered once:
    /// when the later of its factors is examined.
    /// </para>
    /// <para>
    /// <b>Order.</b> Deterministic: factors in the order of the form (source order, then the results in the order they were produced),
    /// each against the earlier ones in that order, the rules in plan order (the dispatch's own).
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
        bool applied = false;
        int attempts = 0, examinations = 0;
        for (int later = 1; later < candidates.Count; later++)
        {
            for (int earlier = 0; earlier < later; earlier++)
            {
                if (attempts >= MultiplicativePairMaxAttempts || examinations >= MultiplicativePairMaxExaminations)
                {
                    if (statistics is not null) statistics.PairBoundReached++;
                    goto Done;
                }

                // Every pair examined is charged, dispatched or not (J1).
                examinations++;
                ExpressionResourceBudget.ConsumeStructuralVisit();
                if (statistics is not null) statistics.PairExaminations++;
                if (TryApplyPair(rules, form, candidates, candidates[earlier], candidates[later], ref attempts)) applied = true;
            }
        }

    Done:
        if (applied)
        {
            // The consumed factors are removed once, in order.
            atomics.RemoveAll(static atomic => atomic.Up == 0 && atomic.Down == 0);
        }

        return applied;

        // The fits of the atomic factor at the given position; null when it fits no slot of any selective rule.
        PairCandidate? Classify(ExpressionTransformer.FlattenPairRules pairRules, int index)
        {
            Expression factor = atomics[index].Factor;
            if (statistics is not null) statistics.PairClassifications++;
            ulong directLeft = FlattenPairFit(pairRules, factor, pairRules.Direct, 0);
            ulong directRight = FlattenPairFit(pairRules, factor, pairRules.Direct, 1);
            ulong inverseLeft = FlattenPairFit(pairRules, factor, pairRules.Inverse, 0);
            ulong inverseRight = FlattenPairFit(pairRules, factor, pairRules.Inverse, 1);
            if ((directLeft | directRight | inverseLeft | inverseRight) == 0) return null;
            if (statistics is not null) statistics.PairCandidates++;
            return new PairCandidate(index, directLeft, directRight, inverseLeft, inverseRight);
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
    /// <returns><see langword="true"/> when a rule applied.</returns>
    private bool TryApplyPair(ExpressionTransformer.FlattenPairRules rules, MultiplicativeNormalForm form, List<PairCandidate> candidates, PairCandidate first, PairCandidate second, ref int attempts)
    {
        List<(Expression Factor, long Up, long Down)> atomics = form.Atomics;
        bool applied = false;

        // The four orientations, in a fixed order: direct-direct, direct-inverse, inverse-direct, inverse-inverse.
        for (int orientation = 0; orientation < 4; orientation++)
        {
            bool firstInverted = orientation >= 2, secondInverted = (orientation & 1) != 0;
            long firstCount = firstInverted ? atomics[first.Index].Down : atomics[first.Index].Up;
            long secondCount = secondInverted ? atomics[second.Index].Down : atomics[second.Index].Up;
            if (firstCount == 0 || secondCount == 0) continue;

            // The binary node the orientations give: a quotient has its direct factor on the left.
            ExpressionType operation;
            PairCandidate left, right;
            if (firstInverted == secondInverted)
            {
                (operation, left, right) = (rules.Direct, first, second);
            }
            else
            {
                operation = rules.Inverse;
                (left, right) = firstInverted ? (second, first) : (first, second);
            }

            ulong fit = operation == rules.Direct ? left.DirectLeft & right.DirectRight : left.InverseLeft & right.InverseRight;
            if (fit == 0) continue;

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
            for (int index = atomics.Count - added; index < atomics.Count; index++)
            {
                if (statistics is not null) statistics.PairClassifications++;
                ulong directLeft = FlattenPairFit(rules, atomics[index].Factor, rules.Direct, 0);
                ulong directRight = FlattenPairFit(rules, atomics[index].Factor, rules.Direct, 1);
                ulong inverseLeft = FlattenPairFit(rules, atomics[index].Factor, rules.Inverse, 0);
                ulong inverseRight = FlattenPairFit(rules, atomics[index].Factor, rules.Inverse, 1);
                if ((directLeft | directRight | inverseLeft | inverseRight) == 0) continue;
                if (statistics is not null) statistics.PairCandidates++;
                candidates.Add(new PairCandidate(index, directLeft, directRight, inverseLeft, inverseRight));
            }
        }

        return applied;

        // Removes occurrences of one side of an atomic factor.
        void Consume(int index, bool inverted, long count)
        {
            (Expression factor, long up, long down) = atomics[index];
            atomics[index] = inverted ? (factor, up, down - count) : (factor, up - count, down);
        }
    }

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
            if (occurrences >= 2 * consumed) return false;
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
