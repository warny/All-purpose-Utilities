using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// The recognition and the merge of opposite sum factors (mission F3, <c>docs/expressions/SimplifierFlatten.md</c> §27): two
/// products of the same factors whose single sum factors are opposite, <c>2 * (x - y)</c> and <c>4 * (y - x)</c>, are two
/// orientations of one logical factor, and their coefficients merge as those of identical products do.
/// </summary>
public partial class ExpressionSimplifier
{
    /// <summary>
    /// The largest number of terms of a sum factor the recognition collects; a longer sum keeps the historical behavior. The
    /// comparison of two sums is bounded by the square of this number of hashed term comparisons.
    /// </summary>
    internal const int OppositeSumTerms = 16;

    /// <summary>
    /// The largest number of distinct logical factors (groups) a canonicalization compares its candidates with: a candidate that
    /// matches none of them while this many groups exist stays on its own, so the comparisons are linear in the number of terms.
    /// </summary>
    internal const int OppositeFactorGroups = 8;

    /// <summary>Backing field of <see cref="OppositeFactorRecognitionDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_oppositeFactorRecognitionDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the products of opposite sum factors keep their terms (F3 off, as on <c>master</c>
    /// <c>7ac4a329</c>). Audits and tests only. <see langword="false"/> by default.
    /// </summary>
    internal static bool OppositeFactorRecognitionDisabled
    {
        get => t_oppositeFactorRecognitionDisabled;
        set => t_oppositeFactorRecognitionDisabled = value;
    }

    /// <summary>The relation of two sum factors (F3, <see cref="RelateSums"/>).</summary>
    internal enum SumRelation : byte
    {
        /// <summary>Different, or not admissible to the analysis: never taken as an opposition.</summary>
        Different,

        /// <summary>The same signed terms.</summary>
        Same,

        /// <summary>The same terms with every sign inverted, the constants opposite.</summary>
        Opposite,
    }

    /// <summary>
    /// A product of one sum factor recognized by <see cref="MergeOppositeFactorProducts"/>: its numeric coefficient, its other
    /// factors and the signed terms of its sum.
    /// </summary>
    /// <param name="Index">The index of the term in the canonicalization.</param>
    /// <param name="Coefficient">Its single numeric coefficient, or <see langword="null"/> for an implicit <c>1</c>.</param>
    /// <param name="Rest">The factors other than the coefficient and the sum.</param>
    /// <param name="RestHash">An order-independent combination of the raw hashes of <paramref name="Rest"/>.</param>
    /// <param name="Sum">The sum factor.</param>
    private sealed record OppositeCandidate(int Index, ConstantExpression? Coefficient, List<Expression> Rest, int RestHash, Expression Sum)
    {
        /// <summary>The non-constant signed terms of the sum, with their raw hashes, once collected.</summary>
        public List<(Expression Term, bool IsNegative, int Hash)>? Terms;

        /// <summary>The single numeric constant term of the sum, if any.</summary>
        public ConstantExpression? Constant;

        /// <summary>Whether the sum was collected and is admissible (bounded, no <c>NaN</c>, one finite constant at most).</summary>
        public bool? Admissible;

        /// <summary>
        /// The orientation-independent signature of the sum (<see cref="SumSignature"/>), once collected: equal for a sum and its
        /// opposite, a prefilter only, never a proof of a relation.
        /// </summary>
        public int Signature;
    }

    /// <summary>
    /// Merges the coefficients of the products of a canonicalization whose sum factors are opposite (F3): <c>2 * S + 4 * T</c>, with
    /// <c>T</c> the opposite of <c>S</c> and the other factors identical, is <c>(2 - 4) * S</c>, rebuilt as <c>2 * T</c>.
    /// </summary>
    /// <param name="terms">The inert signed terms of a canonicalization, after the merges of identical monomials; updated in place.</param>
    /// <param name="type">The type of the sum.</param>
    /// <remarks>
    /// <para>
    /// <b>Why.</b> F (§26.4) carries the sign of a subtracted product of a mixed sum in its sum, so a level orients
    /// <c>q - t - t</c> (<c>t = 2 * (x - y)</c>) into <c>q + 4 * (y - x)</c>; a later level that adds <c>t</c> again met two
    /// products whose sums are opposite, which no factoring of the engine relates (they compare structurally, and opposite sums are
    /// not equal): <c>((q - t) - t) + t</c> stayed <c>q + (2 * (x - y) + 4 * (y - x))</c> (§26.13).
    /// </para>
    /// <para>
    /// <b>The logical factor.</b> A recognized product is <c>c * R * S</c>: <c>c</c> its single numeric coefficient (or <c>1</c>),
    /// <c>R</c> its other factors and <c>S</c> its single ordinary sum (<see cref="TryFindSingleSumFactor"/>). Two products are two
    /// orientations of one logical factor when their <c>R</c> are the same multiset (raw structural equality) and their sums are
    /// <see cref="SumRelation.Same"/> or <see cref="SumRelation.Opposite"/> (<see cref="RelateSums"/>). A group is relative to its
    /// first member, the reference: a member contributes <c>±c</c>, its sign inverted once when it is subtracted and once when its
    /// sum is opposite to the reference's, never twice by another path. The comparer and the factor probe are unchanged: an
    /// opposition is never an equality.
    /// </para>
    /// <para>
    /// <b>Scope.</b> Only the groups holding both orientations are merged: a group of identical products keeps the historical
    /// cancellation and merges (<see cref="OrientNegativeFactoredProducts"/>, the binary factorings), so no historical form changes
    /// without an opposite factor. Built-in types with an ordinary negation and a coefficient magnitude (<see cref="int"/>,
    /// <see cref="long"/>, <see cref="float"/>, <see cref="double"/>, the domain of <see cref="CoefficientMagnitude"/>), terms
    /// already inert (the pinned terms were split off), sums of an operator that does not throw (<see cref="CanonicalizesOperator"/>),
    /// at most <see cref="OppositeSumTerms"/> terms, one finite constant at most and no <c>NaN</c>.
    /// </para>
    /// <para>
    /// <b>The merged term.</b> The coefficients are summed with <see cref="SumCoefficients"/>, as identical monomials merge (modular
    /// for the integers, IEEE-754 for the floating-point types: the reassociation and distributivity latitude of S3 the binary
    /// factorings already take). A zero sum drops the group, exactly the cancellation of <c>t - t</c>. Otherwise the term is built
    /// with the magnitude of the sum and the orientation in which it is positive, an orientation present in the group (the
    /// reference's for a positive sum, the first opposite member's for a negative one), so nothing is canonicalized again and the
    /// result does not depend on which member came first: <c>2 * S + 4 * T</c> and <c>4 * T + 2 * S</c> both give <c>2 * T</c>, the
    /// form F gives to <c>-(2 * S)</c>. A sum whose magnitude is not representable (<c>int.MinValue</c>) or not finite keeps the group, and so does a merged
    /// product that would be its sum alone (a magnitude of <c>1</c> and no other factor): the enclosing level would collect its
    /// terms and a later level could no longer relate it, a result depending on the association.
    /// </para>
    /// <para>
    /// <b>Comparer simplifications.</b> A simplification the comparer makes (<see cref="ComparisonMemoDepth"/> above zero: a factor
    /// probe of the binary rules, a public comparison) merges nothing, as the binary finishing of mission B: the factors the binary
    /// rules see as equal stay those of <c>master</c>, and the comparer's equality and hash both use that one simplification. A
    /// merged coefficient sum seen by a probe (diff#3627, <c>z * (1 - x) + 1 + z * (x - 1)</c> equal to <c>1</c>) made the rule
    /// factor a whole chain by the unsimplified sum, a result the next call rewrote.
    /// </para>
    /// <para>
    /// <b>Order and cost.</b> The bounded structural recognition of each term (at most <see cref="OrientedProductFactors"/> factors
    /// on the right spine, §24), then the products are bucketed by the hash of their other factors; the sums are collected
    /// (counted against the structural budget, at most <see cref="OppositeSumTerms"/> terms) only in the buckets of two products or
    /// more, and each candidate is compared with at most <see cref="OppositeFactorGroups"/> groups, a hash first and the raw
    /// structural equality on a hash match only. A collision never relates anything. The terms are inert, so no effect is analyzed
    /// and nothing is evaluated: the coefficients are constants of the tree.
    /// </para>
    /// </remarks>
    private void MergeOppositeFactorProducts(List<(Expression Term, bool IsNegative)> terms, Type type)
    {
        // A simplification the comparer makes (a factor probe, ComparisonMemoDepth above zero) keeps the historical forms, as the
        // binary finishing does (mission B): its result decides which factors the binary rules see as equal, and a merged sum there
        // (diff#3627: a coefficient sum of opposite products equal to 1) made the rule factor a whole chain by it.
        if (t_oppositeFactorRecognitionDisabled || _comparisonMemoDepth > 0 || !StabilizesRebuiltForms || terms.Count < 2) return;
        if (type != typeof(int) && type != typeof(long) && type != typeof(double) && type != typeof(float)) return;

        // 1. The bounded recognition, bucketed by the hash of the other factors.
        Dictionary<int, List<OppositeCandidate>>? buckets = null;
        int recognized = 0;
        for (int index = 0; index < terms.Count; index++)
        {
            if (!HoldsSumFactor(terms[index].Term) || !TryRecognizeOppositeCandidate(terms[index].Term, index, type, out OppositeCandidate? candidate)) continue;
            buckets ??= [];
            if (!buckets.TryGetValue(candidate.RestHash, out List<OppositeCandidate>? bucket)) buckets.Add(candidate.RestHash, bucket = []);
            bucket.Add(candidate);
            recognized++;
        }

        if (buckets is null || recognized < 2) return;

        SimplificationMetadataStatistics? statistics = t_metadataStatistics;
        bool[]? removed = null;
        List<(Expression Term, bool IsNegative)>?[]? replacements = null;
        foreach (List<OppositeCandidate> bucket in buckets.Values)
        {
            if (bucket.Count < 2) continue;

            // 2. The groups: each candidate joins the first group of its signature whose reference has the same other factors and a
            // related sum. The signature (equal for a sum and its opposite) sends every occurrence of one logical factor to the same
            // sub-bucket whatever the order of collection, so the cap of OppositeFactorGroups only applies to colliding signatures.
            var groups = new List<List<(OppositeCandidate Member, SumRelation Relation)>>();
            var bySignature = new Dictionary<int, List<List<(OppositeCandidate Member, SumRelation Relation)>>>();
            foreach (OppositeCandidate candidate in bucket)
            {
                if (!IsAdmissibleSum(candidate)) continue;
                if (!bySignature.TryGetValue(candidate.Signature, out List<List<(OppositeCandidate Member, SumRelation Relation)>>? signatureGroups))
                {
                    bySignature.Add(candidate.Signature, signatureGroups = []);
                }

                List<(OppositeCandidate, SumRelation)>? joined = null;
                SumRelation relation = SumRelation.Different;
                foreach (List<(OppositeCandidate Member, SumRelation Relation)> group in signatureGroups)
                {
                    OppositeCandidate reference = group[0].Member;
                    if (statistics is not null) statistics.OppositeFactorComparisons++;
                    if (!HaveSameFactors(reference.Rest, candidate.Rest)) continue;
                    relation = RelateSums(reference, candidate);
                    if (relation == SumRelation.Different) continue;
                    joined = group;
                    break;
                }

                if (joined is not null)
                {
                    joined.Add((candidate, relation));
                }
                else if (signatureGroups.Count < OppositeFactorGroups)
                {
                    List<(OppositeCandidate Member, SumRelation Relation)> created = [(candidate, SumRelation.Same)];
                    signatureGroups.Add(created);
                    groups.Add(created);
                }
            }

            // 3. The merge of each group holding both orientations, then 4. the reconstruction.
            foreach (List<(OppositeCandidate Member, SumRelation Relation)> group in groups)
            {
                if (!TryMergeOppositeGroup(terms, group, type, out List<(Expression Term, bool IsNegative)> merged)) continue;
                if (statistics is not null) statistics.OppositeFactorMerges++;
                removed ??= new bool[terms.Count];
                replacements ??= new List<(Expression Term, bool IsNegative)>?[terms.Count];
                foreach ((OppositeCandidate member, _) in group) removed[member.Index] = true;
                replacements[group[0].Member.Index] = merged;
            }
        }

        if (removed is null) return;

        // The merged terms take the place of the reference of their group, the other terms keep their order.
        var source = terms.ToArray();
        terms.Clear();
        for (int index = 0; index < source.Length; index++)
        {
            if (replacements![index] is { } merged) terms.AddRange(merged);
            if (!removed[index]) terms.Add(source[index]);
        }
    }

    /// <summary>
    /// Test support: the relation F3 establishes between two sum factors (<see cref="RelateSums"/>), each collected as a candidate
    /// sum would be (<see cref="IsAdmissibleSum"/>); an inadmissible sum gives <see cref="SumRelation.Different"/>.
    /// </summary>
    /// <param name="left">The first sum.</param>
    /// <param name="right">The second sum.</param>
    /// <returns>The relation.</returns>
    internal static SumRelation RelateSumFactorsForTesting(Expression left, Expression right)
    {
        var first = new OppositeCandidate(0, null, [], 0, left);
        var second = new OppositeCandidate(1, null, [], 0, right);
        return left.Type == right.Type && IsAdmissibleSum(first) && IsAdmissibleSum(second) ? RelateSums(first, second) : SumRelation.Different;
    }

    /// <summary>Test support: whether F3 recognizes <paramref name="term"/> as a product of one sum factor (<see cref="TryRecognizeOppositeCandidate"/>).</summary>
    /// <param name="term">A term.</param>
    /// <returns><see langword="true"/> for a candidate.</returns>
    internal static bool RecognizesOppositeCandidateForTesting(Expression term) => TryRecognizeOppositeCandidate(term, 0, term.Type, out _);

    /// <summary>
    /// The pre-test of the recognition, without allocating: whether the right spine of ordinary multiplications of
    /// <paramref name="term"/> (at most <see cref="OrientedProductFactors"/> factors, the walk of <see cref="TryCollectCanonicalFactors"/>)
    /// holds an addition or a subtraction among its factors. Most products have no sum factor and stop here.
    /// </summary>
    /// <param name="term">An inert term.</param>
    /// <returns><see langword="true"/> when the term may be a candidate.</returns>
    private static bool HoldsSumFactor(Expression term)
    {
        Expression node = term;
        int factors = 0;
        while (node is BinaryExpression { NodeType: ExpressionType.Multiply } multiply && ++factors < OrientedProductFactors)
        {
            if (multiply.Left is BinaryExpression { NodeType: ExpressionType.Add or ExpressionType.Subtract }) return true;
            node = multiply.Right;
        }

        return factors > 0 && node is BinaryExpression { NodeType: ExpressionType.Add or ExpressionType.Subtract };
    }

    /// <summary>
    /// Recognizes a product of one sum factor (<see cref="TryFindSingleSumFactor"/>) and splits its factors into its single numeric
    /// coefficient, its other factors and its sum, without collecting the sum.
    /// </summary>
    /// <param name="term">An inert term of the canonicalization.</param>
    /// <param name="index">Its index.</param>
    /// <param name="type">The type of the sum.</param>
    /// <param name="candidate">Receives the candidate, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> for a candidate.</returns>
    /// <remarks>
    /// Two numeric constants among the factors, a non-finite coefficient, or a factor the factories may not read
    /// (<see cref="IsMergeableFactor"/>: an extension node, a call of a method that is not a runtime reflection object) refuse the
    /// term, by type tests only.
    /// </remarks>
    private static bool TryRecognizeOppositeCandidate(Expression term, int index, Type type, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out OppositeCandidate? candidate)
    {
        candidate = null;
        if (!TryFindSingleSumFactor(term, out List<Expression>? factors, out int sumIndex)) return false;

        ConstantExpression? coefficient = null;
        var rest = new List<Expression>(factors.Count - 1);
        int restHash = 0;
        for (int factor = 0; factor < factors.Count; factor++)
        {
            if (factor == sumIndex) continue;
            Expression current = factors[factor];
            if (!IsMergeableFactor(current)) return false;
            if (current is ConstantExpression constant && constant.Value is { } value && ReferenceEquals(constant.Type, type) && ReferenceEquals(value.GetType(), type))
            {
                if (coefficient is not null || !IsFiniteValue(value)) return false;
                coefficient = constant;
                continue;
            }

            rest.Add(current);
            restHash += GetStructuralHash(current, record: false);
        }

        if (!ReferenceEquals(factors[sumIndex].Type, type)) return false;
        candidate = new OppositeCandidate(index, coefficient, rest, restHash, factors[sumIndex]);
        return true;
    }

    /// <summary>
    /// Collects the sum of a candidate on first use: its non-constant signed terms with their raw hashes and its constant, at most
    /// <see cref="OppositeSumTerms"/> terms, counted against the structural budget.
    /// </summary>
    /// <param name="candidate">The candidate.</param>
    /// <returns><see langword="false"/> for a sum the analysis does not admit: too long, a <c>NaN</c>, two constants or a non-finite one, no other term.</returns>
    private static bool IsAdmissibleSum(OppositeCandidate candidate)
    {
        if (candidate.Admissible is { } known) return known;
        candidate.Admissible = false;
        var collected = new List<(Expression Term, bool IsNegative)>();
        if (!CollectOppositeSumTerms(collected, candidate.Sum)) return false;

        var terms = new List<(Expression Term, bool IsNegative, int Hash)>(collected.Count);
        Type type = candidate.Sum.Type;
        foreach ((Expression term, bool isNegative) in collected)
        {
            if (term is ConstantExpression constant && constant.Value is { } value && ReferenceEquals(value.GetType(), type))
            {
                if (candidate.Constant is not null || !IsFiniteValue(value)) return false;

                // A subtracted constant is held by its opposite, folded as the canonicalization folds it (modular, exact).
                candidate.Constant = isNegative ? FoldConstants(ExpressionType.Subtract, type, Convert.ChangeType(0, type), value) : constant;
                if (candidate.Constant is null) return false;
                continue;
            }

            terms.Add((term, isNegative, GetStructuralHash(term, record: false)));
        }

        if (terms.Count == 0 || terms.Count > OppositeSumTerms) return false;
        candidate.Terms = terms;
        candidate.Signature = SumSignature(terms);
        candidate.Admissible = true;
        return true;
    }

    /// <summary>
    /// The largest number of nodes <see cref="CollectOppositeSumTerms"/> visits: a canonical sum of <see cref="OppositeSumTerms"/>
    /// terms writes each subtracted term <c>0 - t</c> (three nodes) under one addition, plus one constant.
    /// </summary>
    private const int OppositeSumNodes = 4 * OppositeSumTerms + 4;

    /// <summary>
    /// Collects the signed terms of an ordinary sum for F3, as <see cref="CollectAdditiveTerms"/> collects them, iteratively, one
    /// structural visit consumed per node, the zero constants of the canonical <c>0 - t</c> skipped.
    /// </summary>
    /// <param name="terms">Receives the terms (zero constants excluded).</param>
    /// <param name="sum">The sum.</param>
    /// <returns>
    /// <see langword="false"/> as soon as more than <see cref="OppositeSumTerms"/> + 1 terms (one constant) are found, more than
    /// <see cref="OppositeSumNodes"/> nodes are visited, or a <c>NaN</c> is met: the work is bounded whatever the shape, a shared
    /// subtree being visited once per occurrence (an additive DAG stops at the node cap).
    /// </returns>
    private static bool CollectOppositeSumTerms(List<(Expression Term, bool IsNegative)> terms, Expression sum)
    {
        var pending = new Stack<(Expression Node, bool IsNegative)>();
        pending.Push((sum, false));
        int visited = 0;
        while (pending.Count > 0)
        {
            if (++visited > OppositeSumNodes) return false;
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

            if (IsNaNConstant(node) || terms.Count > OppositeSumTerms) return false;
            if (!IsOrdinaryZeroConstant(node)) terms.Add((node, negative));
        }

        return true;
    }

    /// <summary>
    /// The orientation-independent signature of the non-constant signed terms of a sum: the raw hash of each term, signed relative to
    /// the sign of the term of the smallest hash, summed. A sum and its opposite invert every sign, the reference's included, so they
    /// have the same signature; the order and the association of the terms do not matter. When the smallest hash is held by terms of
    /// both signs (a tie no order may break), the signs are ignored altogether. The constant is left out (the relation compares it).
    /// </summary>
    /// <param name="terms">The collected terms of an admissible sum.</param>
    /// <returns>The signature: a prefilter of the groups, equal hashes never prove a relation.</returns>
    private static int SumSignature(List<(Expression Term, bool IsNegative, int Hash)> terms)
    {
        int smallest = int.MaxValue;
        bool? referenceIsNegative = null;
        bool ambiguous = false;
        foreach ((_, bool isNegative, int hash) in terms)
        {
            if (hash < smallest)
            {
                smallest = hash;
                referenceIsNegative = isNegative;
                ambiguous = false;
            }
            else if (hash == smallest && referenceIsNegative != isNegative)
            {
                ambiguous = true;
            }
        }

        int signature = terms.Count * 486187739;
        foreach ((_, bool isNegative, int hash) in terms)
        {
            signature = unchecked(signature + (ambiguous || isNegative == referenceIsNegative ? hash : -hash));
        }

        return ambiguous ? ~signature : signature;
    }

    /// <summary>
    /// Whether the sum of a candidate holds two terms of the same sign whose canonical keys tie although they are written differently
    /// (free parameters of one type, limitation L-3): such a sum has more than one canonical writing, chosen by the order of
    /// collection, so a merge of its group could depend on which writing a level met first. The group then keeps its terms, as without
    /// F3. At most <see cref="OppositeSumTerms"/>² key comparisons, the keys read from the operation's table when stored.
    /// </summary>
    /// <param name="candidate">An admissible candidate.</param>
    /// <param name="scopes">The lexical scope snapshot of the keys.</param>
    /// <returns><see langword="true"/> when two terms tie.</returns>
    private static bool HasTiedTerms(OppositeCandidate candidate, ParameterExpression[][] scopes)
    {
        List<(Expression Term, bool IsNegative, int Hash)> terms = candidate.Terms!;
        for (int first = 0; first < terms.Count; first++)
        {
            for (int second = first + 1; second < terms.Count; second++)
            {
                if (terms[first].IsNegative != terms[second].IsNegative) continue;
                if (GetCanonicalKey(terms[first].Term, scopes, record: false).CompareTo(GetCanonicalKey(terms[second].Term, scopes, record: false)) != 0) continue;
                if (!GroupEquals(terms[first].Term, terms[second].Term)) return true;
            }
        }

        return false;
    }

    /// <summary>Whether two lists of factors are the same multiset: equal raw hashes first, then the raw structural equality.</summary>
    /// <param name="left">The first factors.</param>
    /// <param name="right">The second factors.</param>
    /// <returns><see langword="true"/> for the same factors, with their multiplicities.</returns>
    private static bool HaveSameFactors(List<Expression> left, List<Expression> right)
    {
        if (left.Count != right.Count) return false;
        if (left.Count == 0) return true;
        Span<bool> used = left.Count <= OrientedProductFactors ? stackalloc bool[OrientedProductFactors] : new bool[left.Count];
        used.Clear();
        foreach (Expression factor in right)
        {
            int hash = GetStructuralHash(factor, record: false);
            bool found = false;
            for (int index = 0; index < left.Count; index++)
            {
                if (used[index] || GetStructuralHash(left[index], record: false) != hash || !GroupEquals(left[index], factor)) continue;
                used[index] = true;
                found = true;
                break;
            }

            if (!found) return false;
        }

        return true;
    }

    /// <summary>
    /// The relation of the sums of two admissible candidates (F3): <see cref="SumRelation.Same"/> when their signed terms are the
    /// same multiset and their constants equal, <see cref="SumRelation.Opposite"/> when every sign is inverted and the constants are
    /// opposite, <see cref="SumRelation.Different"/> otherwise.
    /// </summary>
    /// <param name="reference">The reference of a group.</param>
    /// <param name="candidate">The candidate compared with it.</param>
    /// <returns>The relation; never an opposition that was not established term by term.</returns>
    /// <remarks>
    /// The terms are compared by raw hash, then by raw structural equality (<see cref="GroupEquals"/>), each term of the candidate
    /// matched with one unused term of the reference, so the multiplicities count; an association or an order the canonicalization
    /// may permute does not matter. No term is simplified, expanded or evaluated: <c>2 * (x - y)</c> as a term of a sum is not
    /// related to <c>x - y</c> written as two terms. The constants are boxed values of the type, compared by value: the opposite of
    /// <c>int.MinValue</c> is itself, as at run time, which is the ring opposite of the modular type.
    /// </remarks>
    private static SumRelation RelateSums(OppositeCandidate reference, OppositeCandidate candidate)
    {
        List<(Expression Term, bool IsNegative, int Hash)> left = reference.Terms!, right = candidate.Terms!;
        if (left.Count != right.Count) return SumRelation.Different;
        if (Matches(left, right, invert: false) && ConstantsRelate(reference.Constant, candidate.Constant, opposite: false)) return SumRelation.Same;
        if (Matches(left, right, invert: true) && ConstantsRelate(reference.Constant, candidate.Constant, opposite: true)) return SumRelation.Opposite;
        return SumRelation.Different;

        static bool Matches(List<(Expression Term, bool IsNegative, int Hash)> left, List<(Expression Term, bool IsNegative, int Hash)> right, bool invert)
        {
            Span<bool> used = stackalloc bool[OppositeSumTerms];
            used.Clear();
            foreach ((Expression term, bool isNegative, int hash) in right)
            {
                bool found = false;
                for (int index = 0; index < left.Count; index++)
                {
                    (Expression leftTerm, bool leftIsNegative, int leftHash) = left[index];
                    if (used[index] || leftHash != hash || leftIsNegative != (isNegative ^ invert) || !GroupEquals(leftTerm, term)) continue;
                    used[index] = true;
                    found = true;
                    break;
                }

                if (!found) return false;
            }

            return true;
        }

        static bool ConstantsRelate(ConstantExpression? left, ConstantExpression? right, bool opposite)
        {
            if (left is null || right is null) return left is null && right is null;
            object expected = opposite ? FoldConstants(ExpressionType.Subtract, left.Type, Convert.ChangeType(0, left.Type), left.Value)?.Value! : left.Value!;
            return expected is not null && expected.Equals(right.Value);
        }
    }

    /// <summary>
    /// Merges a group of products of one logical factor holding both orientations (F3, <see cref="MergeOppositeFactorProducts"/>).
    /// </summary>
    /// <param name="terms">The signed terms of the canonicalization.</param>
    /// <param name="group">The members, the first one the reference, each with the relation of its sum to the reference's.</param>
    /// <param name="type">The type of the sum.</param>
    /// <param name="merged">Receives the merged added term, or nothing when the coefficients cancel.</param>
    /// <returns>
    /// <see langword="false"/> when the group is kept: one orientation only, a sum that is refused, not finite or not representable,
    /// or a merged product that would be its sum alone (a magnitude of <c>1</c> and no other factor).
    /// </returns>
    private bool TryMergeOppositeGroup(List<(Expression Term, bool IsNegative)> terms, List<(OppositeCandidate Member, SumRelation Relation)> group, Type type, out List<(Expression Term, bool IsNegative)> merged)
    {
        merged = [];
        if (group.Count < 2) return false;
        OppositeCandidate? opposite = null;
        foreach ((OppositeCandidate member, SumRelation relation) in group)
        {
            if (relation == SumRelation.Opposite)
            {
                opposite = member;
                break;
            }
        }

        if (opposite is null) return false;

        // The signed coefficient of each occurrence relative to the reference: inverted once by a subtraction, once by an opposite
        // sum (both together cancel).
        var coefficients = new List<(Expression Term, bool IsNegative)>(group.Count);
        ConstantExpression? one = null;
        foreach ((OppositeCandidate member, SumRelation relation) in group)
        {
            bool isNegative = terms[member.Index].IsNegative ^ relation == SumRelation.Opposite;
            coefficients.Add((member.Coefficient ?? (one ??= Expression.Constant(Convert.ChangeType(1, type), type)), isNegative));
        }

        if (SumCoefficients(coefficients, type) is not { } sum || !IsFiniteValue(sum)) return false;
        if (NumericValueEquals(sum, 0)) return true;

        // The magnitude and the orientation in which it is positive, both present in the group: nothing is canonicalized again.
        object magnitude = CoefficientMagnitude(sum);
        bool negative = !ReferenceEquals(magnitude, sum);
        if (IsNegativeValue(magnitude)) return false;
        OppositeCandidate oriented = negative ? opposite : group[0].Member;

        // The representative must not depend on which member comes first: every member of the retained orientation has the same
        // sum and the same other factors, structurally and in the same order (raw equality). Members related Same but written
        // differently (two associations of one sum, free parameters whose canonical keys tie, L-3) keep the group as it is.
        SumRelation retained = negative ? SumRelation.Opposite : SumRelation.Same;
        ParameterExpression[][] scopes = CaptureLexicalScopeSnapshot();
        foreach ((OppositeCandidate member, _) in group)
        {
            if (HasTiedTerms(member, scopes)) return false;
        }

        foreach ((OppositeCandidate member, SumRelation relation) in group)
        {
            if (relation != retained || ReferenceEquals(member, oriented)) continue;
            if (!GroupEquals(member.Sum, oriented.Sum) || member.Rest.Count != oriented.Rest.Count) return false;
            for (int factor = 0; factor < member.Rest.Count; factor++)
            {
                if (!GroupEquals(member.Rest[factor], oriented.Rest[factor])) return false;
            }
        }

        // The sum alone would be collected into its terms by the enclosing level and lose its identity of factor: a later level
        // then met x - y and 2 * (x - y) apart, a result that depended on the association ((2 * S + 3 * T) + 2 * S against
        // (2 * S + 2 * S) + 3 * T). Such a group keeps its terms, as on master.
        if (oriented.Rest.Count == 0 && NumericValueEquals(magnitude, 1)) return false;

        var factors = new List<Expression>(oriented.Rest.Count + 2);
        if (!NumericValueEquals(magnitude, 1)) factors.Add(Expression.Constant(magnitude, type));
        factors.AddRange(oriented.Rest);
        factors.Add(oriented.Sum);
        Expression product = BuildCanonicalProduct(factors, record: false);
        if (product is UnaryExpression) return false;
        merged.Add((product, false));
        return true;

        static bool IsNegativeValue(object value) => value switch
        {
            int intValue => intValue < 0,
            long longValue => longValue < 0,
            double doubleValue => doubleValue < 0,
            float floatValue => floatValue < 0,
            _ => true,
        };
    }
}
