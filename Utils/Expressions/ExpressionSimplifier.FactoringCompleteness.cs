using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// The switches of mission M2 — FACTORING-COMPLETENESS (<c>docs/expressions/SimplifierFlatten.md</c> §43): the common factors of the
/// coefficient of a binary factoring (H), the greatest common divisor of the numeric coefficients (D), the multiplicities of atomic bases
/// (B) and the recognition of dispersed composite factors (E). Each switch restores the engine of <c>master</c> <c>f3ec4f73</c> for its
/// part, for the audits and the tests only; none is an option of the engine.
/// </summary>
public partial class ExpressionSimplifier
{
    /// <summary>Backing field of <see cref="CoefficientCommonFactorsDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_coefficientCommonFactorsDisabled;

    /// <summary>Backing field of <see cref="CoefficientGcdDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_coefficientGcdDisabled;

    /// <summary>
    /// The number of common divisors <see cref="TryFindCommonDivisor"/> offered on this thread since the current operation detached
    /// its comparison memo (<see cref="DetachComparisonMemo"/>; the scope adds the count of a nested operation to its caller's when it
    /// is disposed). While it is <c>0</c>, no form of the operation, memoized or not, was built with a divisor, so the comparer's form of
    /// an operand of a refused chain is what a second preparation would build as far as the divisor is concerned
    /// (<see cref="KeepsPartialChainForm"/>).
    /// </summary>
    [ThreadStatic]
    private static long t_commonDivisorOffers;

    /// <summary>
    /// The depth of the canonicalizations of residue sums (<see cref="FactorCommonFactors"/>) running on this thread: above zero, the
    /// sum being factored is the residue of a common factor, whose constant term takes part in the common divisor
    /// (<see cref="TryFindCommonDivisor"/>, review R7 of #745); at zero, a whole chain <c>c*x + d</c> keeps the contract of the linear chains.
    /// </summary>
    [ThreadStatic]
    private static int t_residueFactoringDepth;

    /// <summary>Backing field of <see cref="AtomicBaseMultiplicityDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_atomicBaseMultiplicityDisabled;

    /// <summary>Backing field of <see cref="CompositeGroupRecognitionDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_compositeGroupRecognitionDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the coefficient of a binary factoring keeps the historical canonicalization of K (H off:
    /// <c>(2 + 2 * (y * (x1 + x2))) + 2 * y</c> needs two calls again). Audits and tests only; <see langword="false"/> by default.
    /// </summary>
    internal static bool CoefficientCommonFactorsDisabled
    {
        get => t_coefficientCommonFactorsDisabled;
        set => t_coefficientCommonFactorsDisabled = value;
    }

    /// <summary>
    /// Gets or sets, for this thread, whether the global factoring factors only coefficients of equal magnitudes (D off:
    /// <c>6*a*x + 9*a*y + b</c> gives <c>b + a*(6*x + 9*y)</c> again instead of <c>b + 3*(a*(2*x + 3*y))</c>). Audits and tests only;
    /// <see langword="false"/> by default.
    /// </summary>
    internal static bool CoefficientGcdDisabled
    {
        get => t_coefficientGcdDisabled;
        set => t_coefficientGcdDisabled = value;
    }

    /// <summary>
    /// Gets or sets, for this thread, whether only parameters are bases with a multiplicity in the global factoring (B off:
    /// <c>Sin(x) ** 2 + Sin(x)</c> stays). Audits and tests only; <see langword="false"/> by default.
    /// </summary>
    internal static bool AtomicBaseMultiplicityDisabled
    {
        get => t_atomicBaseMultiplicityDisabled;
        set => t_atomicBaseMultiplicityDisabled = value;
    }

    /// <summary>
    /// Gets or sets, for this thread, whether the global factoring ignores the terms of a sum factor dispersed in the chain (E off:
    /// <c>(x + y) * a - (x + y)</c> stays). Audits and tests only; <see langword="false"/> by default.
    /// </summary>
    internal static bool CompositeGroupRecognitionDisabled
    {
        get => t_compositeGroupRecognitionDisabled;
        set => t_compositeGroupRecognitionDisabled = value;
    }

    /// <summary>
    /// Gets or sets, for this thread, every switch of mission M2 at once: <see langword="true"/> gives the engine of <c>master</c>
    /// <c>f3ec4f73</c>. Reads <see langword="true"/> only when every switch is set.
    /// </summary>
    internal static bool FactoringCompletenessDisabled
    {
        get => t_coefficientCommonFactorsDisabled && t_coefficientGcdDisabled && t_atomicBaseMultiplicityDisabled && t_compositeGroupRecognitionDisabled;
        set
        {
            t_coefficientCommonFactorsDisabled = value;
            t_coefficientGcdDisabled = value;
            t_atomicBaseMultiplicityDisabled = value;
            t_compositeGroupRecognitionDisabled = value;
        }
    }

    /// <summary>
    /// Whether a factor of a monomial is a multiplicity of a base for the global factoring: a parameter or an integer power of one
    /// (<see cref="IsMultiplicityBase"/>, missions FLATTEN-MULT-GLOBAL I3 and #740 R5), or, since mission M2 (phase B), an atomic factor
    /// or an integer power of one (<see cref="IsAtomicBase"/>): <c>Sin(x) ** 2</c> is the multiplicity 2 of the base <c>Sin(x)</c>, so
    /// <c>Sin(x) ** 2 + Sin(x)</c> shares the candidate <c>Sin(x)</c> of the smallest multiplicity.
    /// </summary>
    /// <param name="factor">A factor of a monomial.</param>
    /// <param name="base">Receives its base: <paramref name="factor"/> itself for a multiplicity of <c>1</c>.</param>
    /// <param name="exponent">Receives its multiplicity, in <c>[1, 2^53]</c>.</param>
    /// <returns><see langword="true"/> for such a factor.</returns>
    /// <remarks>
    /// <para>
    /// <b>Exactness and the contract.</b> The multiplicities are exact integers, removed and rebuilt by <see cref="PowerOfBase"/> as for a
    /// parameter (R13): <c>B ** m * B ** (k - m)</c> stands for <c>B ** k</c> within the reassociation latitude of the symbolic contract
    /// (S3), exactly as <c>x ** m * x ** (k - m)</c> does. An atomic base is inert, so evaluating it once per factor instead of once per
    /// power moves no observable effect.
    /// </para>
    /// <para>
    /// <b>Gates.</b> The historical gates of the parameter powers apply (<see cref="PowerFactoringDisabled"/>, an operation that may run
    /// user code keeps atomic factors); <see cref="AtomicBaseMultiplicityDisabled"/> restores the parameters alone.
    /// </para>
    /// </remarks>
    private static bool IsFactoringBase(Expression factor, [NotNullWhen(true)] out Expression? @base, out long exponent)
    {
        if (IsMultiplicityBase(factor, out ParameterExpression? parameter, out exponent))
        {
            @base = parameter;
            return true;
        }

        @base = null;
        exponent = 0;

        // Mission M2b (A3, L-14): an inverse factor 1 / d ** k of the quotient expansion (R7) is the multiplicity k of the inverse base 1 / d.
        if (IsInverseMultiplicity(factor, out @base, out exponent)) return true;
        if (t_atomicBaseMultiplicityDisabled || t_powerFactoringDisabled || ExpressionOpacity.IsOpaque(factor) || !ReferenceEquals(factor.Type, typeof(double)) || ExpressionResourceBudget.UserCodeReachable) return false;
        if (factor is BinaryExpression { NodeType: ExpressionType.Power, Left: var powered, Right: ConstantExpression constant } power
            && IsTransparentOrdinaryBinary(power)
            && TryGetIntegerExponent(constant, out long value)
            && value >= 2
            && IsAtomicBase(powered))
        {
            @base = powered;
            exponent = value;
            return true;
        }

        if (!IsAtomicBase(factor)) return false;
        @base = factor;
        exponent = 1;
        return true;
    }

    /// <summary>
    /// Whether <paramref name="expression"/> is an atomic base of mission M2 (phase B): an inert <see cref="double"/> call of a runtime method
    /// (<c>Sin(x)</c>) or an inert factor sum (<c>x + y</c>), the factors a canonical product keeps whole. A parameter is the historical base
    /// (<see cref="IsMultiplicityBase"/>); a product, a quotient, a power or a negation is decomposed by the analysis, never a base.
    /// </summary>
    /// <param name="expression">A factor, or the base of a power factor.</param>
    /// <returns><see langword="true"/> for an atomic base.</returns>
    /// <remarks>Type tests first, the provenance of a method before anything reads it (S5 A-10), then one effect analysis of the base.</remarks>
    private static bool IsAtomicBase(Expression expression)
    {
        if (ExpressionOpacity.IsOpaque(expression) || !ReferenceEquals(expression.Type, typeof(double))) return false;
        bool shape = expression switch
        {
            MethodCallExpression call => ExpressionReflectionProvenance.IsRuntime(call.Method),
            BinaryExpression { NodeType: ExpressionType.Add or ExpressionType.Subtract } sum => IsTransparentOrdinaryBinary(sum),
            _ => false,
        };

        return shape && ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(expression));
    }

    /// <summary>
    /// The depth of the canonicalizations of a factored coefficient (K, <c>CanonicalizeFactoredCoefficient</c>) running on this thread:
    /// above zero, the global factoring of that coefficient merges the <c>c * (sum)</c> pairs of the residue sums it builds
    /// (<see cref="MergeCoefficientPairsOfASum"/>, mission M2, phase H, stability p3grow n = 6 and 8). Never set elsewhere, so a chain keeps
    /// the level-by-level result of the Flatten contract.
    /// </summary>
    [ThreadStatic]
    private static int t_coefficientCanonicalizationDepth;

    /// <summary>The number of terms of a refused boundary result <see cref="FinishDispersedSumFactor"/> searches; a longer one is left alone.</summary>
    private const int DispersedChainTerms = 16;

    /// <summary>The number of terms of a sum factor <see cref="FinishDispersedSumFactor"/> recognizes.</summary>
    private const int DispersedSumTerms = 8;

    /// <summary>
    /// Recognizes, in the result of a refused chain, the terms of a sum factor dispersed in the chain (mission M2, phase E,
    /// <c>docs/expressions/SimplifierFlatten.md</c> §43): a term <c>k * S</c>, <c>S</c> an inert sum, whose every term <c>s</c> is also a term
    /// <c>r * s</c> of the chain, one exact ratio <c>r</c> for all, gives up those terms for <c>(k + r) * S</c>:
    /// <c>x + (y + a*(x + y))</c> gives <c>(1 + a) * (x + y)</c>, <c>(x + y)*a - (x + y)</c> gives <c>(-1 + a) * (x + y)</c>, whatever the
    /// grouping of the source (the binary rules only saw <c>(x + y) + a*(x + y)</c>).
    /// </summary>
    /// <param name="chain">The result of the levels of a refused chain, neither linear nor factorable as a whole.</param>
    /// <param name="statistics">The opt-in counters of the thread, or <see langword="null"/>.</param>
    /// <returns>The new result, or <see langword="null"/> when no sum factor is recognized.</returns>
    /// <remarks>
    /// <para>
    /// <b>Directed, not admitted.</b> Nothing is admitted to the global factoring (<see cref="IsFactorableChain"/> is unchanged, the
    /// regression of the prototype S of the audit #743): only the terms of the sum factor of a composite term are looked for, among the
    /// finished terms of the result, at its boundary. Every term involved is a factorable term (<see cref="IsFactorableTerm"/>: inert
    /// parameters, products, factorable calls and constants) or the composite term itself, a product of factorable factors and of one
    /// ordinary <see cref="double"/> sum of factorable terms; the other terms of the chain are kept as they are.
    /// </para>
    /// <para>
    /// <b>Greedy and deterministic (D6).</b> The composite terms are taken in the canonical order of the result, each consuming the terms
    /// it recognizes, so two sum factors sharing a term (<c>x + y + z + a*(x + y) + b*(y + z)</c>) give the first one only: the result
    /// depends on the canonical form of the chain, never on the grouping of the source.
    /// </para>
    /// <para>
    /// <b>Exactness and the contract.</b> The ratio of each recognized term is its coefficient over the coefficient of its term of the sum,
    /// checked exact (<c>r * cs == ct</c> bit for bit), finite and not zero; <c>r*x + r*y + k*(x + y)</c> is <c>(k + r)*(x + y)</c> by the
    /// distributive identity, the one <see cref="AdditionOfEqualsElements"/> applies to <c>(x + y) + a*(x + y)</c>, within the reassociation
    /// latitude of the symbolic contract (S3). The terms are inert, so no evaluation moves; the pinned terms keep their order
    /// (<see cref="CanonicalizeAdditiveTerms"/>).
    /// </para>
    /// <para>
    /// <b>Bounds.</b> At most <see cref="DispersedChainTerms"/> terms and sum factors of at most <see cref="DispersedSumTerms"/> terms: the
    /// search costs one structural visit per term compared, at most their product, a constant per boundary. A simplification of the
    /// comparer keeps the historical result, as the binary finishing does (<see cref="FinishRefusedBinaryPair"/>); switch
    /// <see cref="CompositeGroupRecognitionDisabled"/>.
    /// </para>
    /// </remarks>
    private Expression? FinishDispersedSumFactor(BinaryExpression chain, FlattenAdmissionStatistics? statistics)
    {
        if (t_compositeGroupRecognitionDisabled || _comparisonMemoDepth > 0 || !ReferenceEquals(chain.Type, typeof(double)) || ExpressionResourceBudget.UserCodeReachable) return null;
        Type type = chain.Type;
        var terms = new List<(Expression Term, bool IsNegative)>();
        if (!TryCollectBoundedAdditiveTerms(chain, DispersedChainTerms, terms) || terms.Count < 2) return null;

        // The decomposition of each factorable term: its signed coefficient and its factor part (null for a term that is not one).
        var parts = new (double Coefficient, Expression? Factors)[terms.Count];
        bool anyComposite = false;
        for (int index = 0; index < terms.Count; index++)
        {
            ExpressionResourceBudget.ConsumeStructuralVisit();
            (Expression term, bool isNegative) = terms[index];
            parts[index] = IsSmallTerm(term) && IsFactorableTerm(term, type) && TryDecomposeSigned(term, isNegative, type, out double coefficient, out Expression? factors) ? (coefficient, factors) : (0, null);
            anyComposite |= parts[index].Factors is null && term is BinaryExpression { NodeType: ExpressionType.Multiply };
        }

        if (!anyComposite) return null;

        // The split of each composite term (its sum factor and other factors), computed once for all the comparisons below.
        var splits = new (Expression? Sum, List<Expression>? Others)[terms.Count];
        for (int index = 0; index < terms.Count; index++)
        {
            if (parts[index].Factors is null && TrySplitSumFactor(terms[index].Term, type, out Expression? split, out List<Expression>? splitOthers)) splits[index] = (split, splitOthers);
        }

        bool[] consumed = new bool[terms.Count];
        List<(Expression Term, bool IsNegative)>? rebuilt = null;
        for (int index = 0; index < terms.Count; index++)
        {
            if (consumed[index] || splits[index] is not { Sum: { } sum, Others: { } others }) continue;

            var sumTerms = new List<(Expression Term, bool IsNegative)>();
            if (!TryCollectBoundedAdditiveTerms(sum, DispersedSumTerms, sumTerms) || sumTerms.Count < 2 || !sumTerms.TrueForAll(term => IsSmallTerm(term.Term) && IsFactorableTerm(term.Term, type))) continue;

            // Each term of the sum is matched with an unconsumed factorable term of the chain of the same factor part, one ratio for all.
            int[] matched = new int[sumTerms.Count];
            double ratio = 0;
            bool recognized = true;
            for (int j = 0; j < sumTerms.Count && recognized; j++)
            {
                (Expression sumTerm, bool sumNegative) = sumTerms[j];
                if (!TryDecomposeSigned(sumTerm, sumNegative, type, out double sumCoefficient, out Expression? sumFactors))
                {
                    recognized = false;
                    break;
                }

                matched[j] = -1;
                for (int candidate = 0; candidate < terms.Count; candidate++)
                {
                    ExpressionResourceBudget.ConsumeStructuralVisit();
                    if (candidate == index || consumed[candidate] || parts[candidate].Factors is not { } candidateFactors || Array.IndexOf(matched, candidate, 0, j) >= 0) continue;
                    if (!SameFactorPart(candidateFactors, sumFactors)) continue;
                    double candidateRatio = parts[candidate].Coefficient / sumCoefficient;
                    if (!double.IsFinite(candidateRatio) || candidateRatio == 0 || candidateRatio * sumCoefficient != parts[candidate].Coefficient) continue;
                    if (j > 0 && BitConverter.DoubleToInt64Bits(candidateRatio) != BitConverter.DoubleToInt64Bits(ratio)) continue;
                    ratio = candidateRatio;
                    matched[j] = candidate;
                    break;
                }

                recognized = matched[j] >= 0;
            }

            // (k + k' + ... + r) * S: the coefficient k of the sum (the other factors, with the sign of the composite term), those of the
            // later composite terms of the same sum (2*(x + y) + b*(x + y), which the binary rule merged on the next call), plus the ratio.
            var coefficientTerms = new List<(Expression Term, bool IsNegative)> { (CoefficientOf(others), terms[index].IsNegative) };
            List<int>? sameSum = null;
            for (int other = index + 1; other < terms.Count; other++)
            {
                ExpressionResourceBudget.ConsumeStructuralVisit();
                if (consumed[other] || splits[other] is not { Sum: { } otherSum, Others: { } otherFactors }) continue;
                if (!ExpressionComparer.StructuralEqualsRaw(sum, otherSum)) continue;
                coefficientTerms.Add((CoefficientOf(otherFactors), terms[other].IsNegative));
                (sameSum ??= []).Add(other);
            }

            if (!recognized && sameSum is null) continue;
            if (recognized) coefficientTerms.Add((Expression.Constant(ratio), false));
            // The coefficient is the whole chain of its sum: its common factors are searched, as the next call's factoring of the product did
            // ((x + 2 * x ** 2) * S gave x * (S * (1 + 2 * x)), nested#671).
            Expression coefficientSum = CanonicalizeAdditiveTerms(coefficientTerms, type, recordMetadata: false, AdditiveFactoring.CommonFactors);
            if (IsOrdinaryZeroConstant(coefficientSum)) continue;

            consumed[index] = true;
            if (recognized) foreach (int term in matched) consumed[term] = true;
            if (sameSum is not null) foreach (int term in sameSum) consumed[term] = true;
            (rebuilt ??= []).Add((BuildCanonicalFactoredProduct(coefficientSum, sum), false));
            if (statistics is not null) statistics.DispersedSumFactorings++;
        }

        if (rebuilt is null) return null;
        for (int index = 0; index < terms.Count; index++)
        {
            if (!consumed[index]) rebuilt.Add(terms[index]);
        }

        return rebuilt.Count == 1 ? rebuilt[0].Term : CanonicalizeAdditiveTerms(rebuilt, type, recordMetadata: false);
    }

    /// <summary>
    /// Whether <see cref="FinishDispersedSumFactor"/> recognizes the sum factor of <paramref name="term"/> once its terms are dispersed in a
    /// coefficient (mission M2, review R4, the reduction of the KM sub-sum guard): the recognition is enabled in this simplification, the
    /// term is split by <see cref="TrySplitSumFactor"/>, and its sum holds two to <see cref="DispersedSumTerms"/> small factorable terms.
    /// </summary>
    /// <param name="term">The composite term the guard refused.</param>
    /// <param name="type">The type of the coefficient.</param>
    /// <returns><see langword="true"/> when E takes the sum over.</returns>
    private bool RecognizesDispersedSum(Expression term, Type type)
    {
        if (t_compositeGroupRecognitionDisabled || _comparisonMemoDepth > 0 || !ReferenceEquals(type, typeof(double)) || ExpressionResourceBudget.UserCodeReachable) return false;
        if (!TrySplitSumFactor(term, type, out Expression? sum, out _)) return false;
        var sumTerms = new List<(Expression Term, bool IsNegative)>();
        return TryCollectBoundedAdditiveTerms(sum, DispersedSumTerms, sumTerms) && sumTerms.Count >= 2
            && sumTerms.TrueForAll(sumTerm => IsSmallTerm(sumTerm.Term) && IsFactorableTerm(sumTerm.Term, type));
    }

    /// <summary>
    /// The signed numeric coefficient and the factor part of a factorable term (<see cref="FinishDispersedSumFactor"/>): <c>-3 * (x * y)</c>
    /// gives <c>-3</c> and <c>x * y</c>, a constant <c>c</c> gives <c>c</c> and no factor part (<see langword="null"/>, a constant factor part).
    /// </summary>
    /// <param name="term">A factorable term.</param>
    /// <param name="isNegative">Its sign in the chain.</param>
    /// <param name="type">The type of the chain, <see cref="double"/>.</param>
    /// <param name="coefficient">Receives the signed coefficient.</param>
    /// <param name="factors">Receives the factor part: the product of the factors, a shared sentinel for a constant term.</param>
    /// <returns><see langword="false"/> for a term with a non-finite coefficient or two constant factors.</returns>
    private bool TryDecomposeSigned(Expression term, bool isNegative, Type type, out double coefficient, [NotNullWhen(true)] out Expression? factors)
    {
        coefficient = 0;
        factors = null;
        if (term is UnaryExpression { NodeType: ExpressionType.Negate } negation && IsOrdinaryUnaryNegate(negation))
        {
            term = negation.Operand;
            isNegative = !isNegative;
        }

        var collected = new List<Expression>(4);
        AdditiveTermFamily family = AdditiveTermAnalysis.Decompose(this, term, type, collected, out ConstantExpression? constant);
        double value = constant?.Value is double number ? number : 1;
        if (!double.IsFinite(value)) return false;
        if (family == AdditiveTermFamily.Constant)
        {
            if (constant is null) return false;
            factors = ConstantFactorPart;
        }
        else
        {
            foreach (Expression factor in collected)
            {
                if (factor is ConstantExpression) return false;
            }

            factors = collected.Count == 1 ? collected[0] : BuildFactorProduct(collected);
        }

        coefficient = isNegative ? -value : value;
        return true;
    }

    /// <summary>The coefficient of a sum factor: the product of the other factors of its term, <c>1</c> when there is none.</summary>
    /// <param name="others">The other factors, from <see cref="TrySplitSumFactor"/>.</param>
    /// <returns>The coefficient.</returns>
    private Expression CoefficientOf(List<Expression> others)
        => others.Count == 0 ? Expression.Constant(1.0) : others.Count == 1 ? others[0] : BuildFactorProduct(others);

    /// <summary>The factor part <see cref="TryDecomposeSigned"/> gives a constant term: compared by reference only.</summary>
    private static readonly Expression ConstantFactorPart = Expression.Constant(1.0);

    /// <summary>Whether two factor parts of <see cref="TryDecomposeSigned"/> are the same: the constant sentinel, or structurally equal products.</summary>
    /// <param name="left">A factor part.</param>
    /// <param name="right">Another one.</param>
    /// <returns><see langword="true"/> when they are the same.</returns>
    private static bool SameFactorPart(Expression left, Expression right)
        => ReferenceEquals(left, ConstantFactorPart) || ReferenceEquals(right, ConstantFactorPart)
            ? ReferenceEquals(left, right)
            : ExpressionComparer.StructuralEqualsRaw(left, right);

    /// <summary>
    /// Splits a composite term of <see cref="FinishDispersedSumFactor"/>: an ordinary product of factorable factors and of exactly one
    /// ordinary <see cref="double"/> sum, which is returned with the other factors.
    /// </summary>
    /// <param name="term">A term of the chain.</param>
    /// <param name="type">The type of the chain.</param>
    /// <param name="sum">Receives the sum factor.</param>
    /// <param name="others">Receives the other factors, in their order.</param>
    /// <returns><see langword="true"/> for such a product.</returns>
    private bool TrySplitSumFactor(Expression term, Type type, [NotNullWhen(true)] out Expression? sum, [NotNullWhen(true)] out List<Expression>? others)
    {
        sum = null;
        others = null;
        if (term is not BinaryExpression { NodeType: ExpressionType.Multiply } product || !IsTransparentOrdinaryBinary(product)) return false;
        if (!IsSmallTransparentProduct(product, DispersedSumTerms)) return false;
        var factors = new List<Expression>(4);
        CollectMultiplicativeFactors(factors, product);
        others = new List<Expression>(factors.Count);
        int calls = 0;
        foreach (Expression factor in factors)
        {
            if (IsTransparentAdditiveNode(factor) && ReferenceEquals(factor.Type, type))
            {
                if (sum is not null) return false;
                sum = factor;
                continue;
            }

            if (!IsFactorableFactor(factor, type, ref calls)) return false;
            others.Add(factor);
        }

        return sum is not null;
    }

    /// <summary>
    /// Merges, in a canonical coefficient, every term <c>c * (s)</c>, <c>s</c> an ordinary sum, with the other terms of the same numeric
    /// coefficient <c>c</c> (mission M2, phase H): <c>2*x1 + 2*(1 + (x1 + x2))</c> gives <c>2*(1 + (x2 + (2*x1)))</c>, the merge the binary
    /// factoring rule of the next call applied (the global factoring keeps the sum an opaque factor, AdditiveTermAnalysis.Decompose). The
    /// inner terms are those of the pair, canonicalized with their monomials merged; the terms are inert (the sum is ordinary arithmetic
    /// of the coefficient, built by the engine), so no evaluation moves.
    /// </summary>
    /// <param name="sum">A canonical coefficient.</param>
    /// <param name="type">Its type.</param>
    /// <returns>The merged coefficient, or <see langword="null"/> when it holds no such pair, or more than <see cref="DispersedChainTerms"/> terms.</returns>
    private Expression? MergeCoefficientPairsOfASum(Expression sum, Type type)
    {
        if (!ReferenceEquals(type, typeof(double)) || !IsTransparentAdditiveNode(sum)) return null;
        var terms = new List<(Expression Term, bool IsNegative)>();
        if (!TryCollectBoundedAdditiveTerms(sum, DispersedChainTerms, terms) || terms.Count < 2) return null;

        // The numeric coefficient of each product term (NaN when there is none) and whether its other factor is a sum.
        var coefficients = new double[terms.Count];
        var others = new Expression?[terms.Count];
        bool anySum = false;
        for (int index = 0; index < terms.Count; index++)
        {
            ExpressionResourceBudget.ConsumeStructuralVisit();
            coefficients[index] = double.NaN;
            if (terms[index].Term is not BinaryExpression { NodeType: ExpressionType.Multiply } product || !IsTransparentOrdinaryBinary(product)) continue;
            (ConstantExpression? constant, Expression other) = product.Left is ConstantExpression left ? (left, product.Right) : (product.Right as ConstantExpression, product.Left);
            if (constant?.Value is not double value || !double.IsFinite(value) || other is ConstantExpression || ExpressionOpacity.IsOpaque(other)) continue;
            coefficients[index] = value;
            others[index] = other;
            anySum |= IsTransparentAdditiveNode(other);
        }

        if (!anySum) return null;
        bool[] consumed = new bool[terms.Count];
        List<(Expression Term, bool IsNegative)>? rebuilt = null;
        for (int index = 0; index < terms.Count; index++)
        {
            if (consumed[index] || others[index] is not { } first || !IsTransparentAdditiveNode(first)) continue;
            List<int>? group = null;
            for (int other = 0; other < terms.Count; other++)
            {
                if (other == index || consumed[other] || others[other] is null) continue;
                if (BitConverter.DoubleToInt64Bits(coefficients[other]) != BitConverter.DoubleToInt64Bits(coefficients[index])) continue;
                (group ??= [index]).Add(other);
            }

            if (group is null) continue;

            // The inner terms, bounded as the coefficient's (a shared sum is never expanded); a group past the bound stays as it is.
            var inner = new List<(Expression Term, bool IsNegative)>();
            bool bounded = true;
            foreach (int member in group)
            {
                var memberTerms = new List<(Expression Term, bool IsNegative)>();
                if (!TryCollectBoundedAdditiveTerms(others[member]!, DispersedChainTerms, memberTerms) || inner.Count + memberTerms.Count > DispersedChainTerms)
                {
                    bounded = false;
                    break;
                }

                foreach ((Expression term, bool isNegative) in memberTerms) inner.Add((term, isNegative != terms[member].IsNegative));
            }

            if (!bounded) continue;
            foreach (int member in group) consumed[member] = true;

            // Review R9 of #745: the inner sum is a chain the next call factored on its own (2*x1 + 2*x2 in it gave 2*(x1 + x2), stability
            // p3grow n = 8 in three calls); its common factors are searched, unless it holds a term c * (sum) already, which a factored group
            // could repeat without being merged with it (the identical monomials are merged before the factoring).
            Expression innerSum = CanonicalizeAdditiveTerms(inner, type, recordMetadata: false,
                inner.Exists(static term => IsCoefficientTimesSum(term.Term)) ? AdditiveFactoring.Monomials : AdditiveFactoring.CommonFactors);
            if (IsOrdinaryZeroConstant(innerSum)) continue;
            (rebuilt ??= []).Add((BuildCanonicalFactoredProduct(Expression.Constant(coefficients[index]), innerSum), false));
        }

        if (rebuilt is null) return null;
        if (t_admissionStatistics is { } statistics) statistics.CoefficientSumPairMerges++;
        for (int index = 0; index < terms.Count; index++)
        {
            if (!consumed[index]) rebuilt.Add(terms[index]);
        }

        return rebuilt.Count == 1 ? rebuilt[0].Term : CanonicalizeAdditiveTerms(rebuilt, type, recordMetadata: false);
    }

    /// <summary>
    /// <see cref="IsOrdinaryBinaryArithmetic"/> after a type test of both operands (ETC R4): a node holding an opaque operand is never read
    /// (its lifting reads the operands' types), and answers <see langword="false"/>.
    /// </summary>
    /// <param name="binary">A binary node.</param>
    /// <returns><see langword="true"/> for an ordinary arithmetic node of transparent operands.</returns>
    private static bool IsTransparentOrdinaryBinary(BinaryExpression binary)
        => !ExpressionOpacity.IsOpaque(binary.Left) && !ExpressionOpacity.IsOpaque(binary.Right) && IsOrdinaryBinaryArithmetic(binary);

    /// <summary><see cref="IsOrdinaryAdditiveNode"/> for an addition or subtraction of transparent operands only (<see cref="IsTransparentOrdinaryBinary"/>).</summary>
    /// <param name="expression">An expression.</param>
    /// <returns><see langword="true"/> for such a node.</returns>
    private static bool IsTransparentAdditiveNode(Expression expression)
        => expression is BinaryExpression { NodeType: ExpressionType.Add or ExpressionType.Subtract } binary && IsTransparentOrdinaryBinary(binary);

    /// <summary>
    /// The canonical product <c>coefficient * factor</c>, as <see cref="BuildFactoredProduct"/> builds a symbolic coefficient's: the factors of
    /// both collected, the coefficient's first, then ordered by <see cref="BuildCanonicalProduct"/> (the form the next call gave the product).
    /// </summary>
    /// <param name="coefficient">The coefficient.</param>
    /// <param name="factor">The factor.</param>
    /// <returns>The canonical product.</returns>
    private Expression BuildCanonicalFactoredProduct(Expression coefficient, Expression factor)
    {
        var factors = new List<Expression>(4);
        CollectMultiplicativeFactors(factors, coefficient);
        CollectMultiplicativeFactors(factors, factor);
        return BuildCanonicalProduct(factors, record: null);
    }

    /// <summary>
    /// The last factored coefficient whose completion by H was withdrawn on this thread (review R9 of #745): the historical coefficient
    /// the product holds, and the completed form H had built for it. Read and cleared by <see cref="FinishWithdrawnCompletion"/>.
    /// </summary>
    [ThreadStatic]
    private static (Expression Historical, Expression Completed)? t_withdrawnCompletion;

    /// <summary>
    /// Gives the root product of a refused chain back the completion H withdrew from its coefficient (review R9 of #745): a coefficient
    /// completed into a numeric multiple of one sum keeps its historical form, so that the enclosing levels still factor its terms with
    /// theirs (stability family m2coef); at the root of the chain no level encloses it, and the product <c>c * coefficient</c> (or its
    /// negation) is rebuilt with the completed form, the constants folded, as the next call built it. Only that exact coefficient node is
    /// recognized (by reference), so nothing else is rewritten and nothing is walked.
    /// </summary>
    /// <param name="result">The result of the levels of a refused chain.</param>
    /// <returns>The rebuilt product, or <see langword="null"/> when <paramref name="result"/> is not that product.</returns>
    private Expression? FinishWithdrawnCompletion(Expression result)
    {
        if (t_withdrawnCompletion is not { } withdrawn) return null;
        t_withdrawnCompletion = null;
        bool negated = result is UnaryExpression negation && IsOrdinaryUnaryNegate(negation);
        Expression candidate = negated ? ((UnaryExpression)result).Operand : result;
        if (candidate is not BinaryExpression { NodeType: ExpressionType.Multiply } product || !IsTransparentOrdinaryBinary(product)) return null;
        Expression? constant = ReferenceEquals(product.Right, withdrawn.Historical) && product.Left is ConstantExpression ? product.Left
            : ReferenceEquals(product.Left, withdrawn.Historical) && product.Right is ConstantExpression ? product.Right
            : null;
        if (constant is null) return null;
        var factors = new List<Expression>(4);
        CollectMultiplicativeFactors(factors, constant);
        CollectMultiplicativeFactors(factors, withdrawn.Completed);

        // The sum of the completed form is a chain the next call admitted on its own: the boundary factoring of a refused chain is applied
        // to it, as FinishRefusedChain applies it to a result (a factorable chain that is not linear, factored once); a sum factor left
        // beside its dispersed terms (2*c + 2*b + 2*(c + b)) is recognized as on a refused boundary result (E, its own domain checks).
        for (int index = 0; index < factors.Count; index++)
        {
            if (AsCrossedAdditiveNode(factors[index]) is not BinaryExpression sum) continue;
            Expression factored = sum;
            if (!IsLinearChain(sum, null, out _, out _) && IsFactorableChain(sum, null, out _))
            {
                var terms = new List<(Expression Term, bool IsNegative)>();
                CollectAdditiveTermsIteratively(terms, sum, new Stack<(Expression Node, bool IsNegative)>());
                factored = NegateSubtractedSum(CanonicalizeAdditiveTerms(terms, sum.Type, recordMetadata: false, AdditiveFactoring.CommonFactors), sum.Type);
            }

            if (IsTransparentAdditiveNode(factored) && FinishDispersedSumFactor((BinaryExpression)factored, t_admissionStatistics) is { } dispersed) factored = dispersed;
            factors[index] = factored;
        }

        Expression rebuilt = BuildCanonicalProduct(factors, record: null);
        if (t_admissionStatistics is { } statistics) statistics.CoefficientCompletionsRestored++;
        return negated ? BuildOrientedNegation(rebuilt) : rebuilt;
    }

    /// <summary>
    /// Whether <paramref name="coefficient"/> is a numeric multiple of one sum, <c>c * (sum)</c> in either order, by type tests only: the
    /// form whose constant folds into the coefficient of an enclosing product (review R9 of #745).
    /// </summary>
    /// <param name="coefficient">A canonical factored coefficient.</param>
    /// <returns><see langword="true"/> for such a product.</returns>
    private static bool IsNumericMultipleOfASum(Expression coefficient)
        => coefficient is UnaryExpression { NodeType: ExpressionType.Negate, Operand: var negated } && IsOrdinaryUnaryNegate((UnaryExpression)coefficient)
            ? IsCoefficientTimesSum(negated)
            : IsCoefficientTimesSum(coefficient);

    /// <summary>
    /// Whether a term is small enough for the recognitions of mission M2 to decompose: not opaque, and, for an ordinary product, a small
    /// product of transparent factors (<see cref="IsSmallTransparentProduct"/>), so that no shared product is expanded.
    /// </summary>
    /// <param name="term">A collected term.</param>
    /// <returns><see langword="true"/> for such a term.</returns>
    private static bool IsSmallTerm(Expression term)
        => !ExpressionOpacity.IsOpaque(term)
            && (term is not BinaryExpression { NodeType: ExpressionType.Multiply } product || !IsTransparentOrdinaryBinary(product) || IsSmallTransparentProduct(product, DispersedSumTerms));

    /// <summary>
    /// Collects the signed additive terms of <paramref name="chain"/> as <see cref="CollectAdditiveTermsIteratively"/> does, but gives up
    /// as soon as more than <paramref name="maximum"/> terms or <c>4 * maximum</c> nodes are met, each node charged one structural visit:
    /// a shared additive DAG (<c>s_k = s_(k-1) + s_(k-1)</c>) is never expanded. An opaque node is a term, never read.
    /// </summary>
    /// <param name="chain">The additive chain.</param>
    /// <param name="maximum">The largest number of terms accepted.</param>
    /// <param name="terms">Receives the terms; its content is unspecified when the method answers <see langword="false"/>.</param>
    /// <returns><see langword="true"/> when the chain holds at most <paramref name="maximum"/> terms.</returns>
    private static bool TryCollectBoundedAdditiveTerms(Expression chain, int maximum, List<(Expression Term, bool IsNegative)> terms)
    {
        var pending = new Stack<(Expression Node, bool IsNegative)>();
        pending.Push((chain, false));
        int nodes = 0;
        while (pending.Count > 0)
        {
            if (++nodes > 4 * maximum) return false;
            ExpressionResourceBudget.ConsumeIterativeStructuralVisits(1);
            (Expression node, bool isNegative) = pending.Pop();
            if (!ExpressionOpacity.IsOpaque(node))
            {
                if (node is BinaryExpression { NodeType: ExpressionType.Add or ExpressionType.Subtract } binary && IsTransparentOrdinaryBinary(binary))
                {
                    pending.Push((binary.Right, binary.NodeType == ExpressionType.Subtract ? !isNegative : isNegative));
                    pending.Push((binary.Left, isNegative));
                    continue;
                }

                if (node is UnaryExpression unary && IsOrdinaryUnaryNegate(unary))
                {
                    pending.Push((unary.Operand, !isNegative));
                    continue;
                }
            }

            if (terms.Count == maximum) return false;
            terms.Add((node, isNegative));
        }

        return true;
    }

    /// <summary>
    /// Whether the ordinary product <paramref name="product"/>, followed through its ordinary multiplications only, holds no opaque node and
    /// at most <paramref name="maximum"/> factors, each node charged one structural visit: the type-test pre-pass of
    /// <see cref="TrySplitSumFactor"/>, which never reads a hostile node and never expands a shared product.
    /// </summary>
    /// <param name="product">The product.</param>
    /// <param name="maximum">The largest number of factors accepted.</param>
    /// <returns><see langword="true"/> for a small product of transparent factors.</returns>
    private static bool IsSmallTransparentProduct(BinaryExpression product, int maximum)
    {
        var pending = new Stack<Expression>();
        pending.Push(product);
        int factors = 0, nodes = 0;
        while (pending.Count > 0)
        {
            if (++nodes > 2 * maximum) return false;
            ExpressionResourceBudget.ConsumeIterativeStructuralVisits(1);
            Expression node = pending.Pop();
            if (ExpressionOpacity.IsOpaque(node)) return false;
            if (node is BinaryExpression { NodeType: ExpressionType.Multiply } multiply && IsTransparentOrdinaryBinary(multiply))
            {
                pending.Push(multiply.Right);
                pending.Push(multiply.Left);
                continue;
            }

            if (++factors > maximum) return false;
        }

        return true;
    }

    /// <summary>
    /// Whether <paramref name="term"/> is a numeric constant times an ordinary sum, in either order (<c>2 * (x1 + x2)</c>): the term the
    /// analysis of the global factoring keeps opaque (<see cref="AdditiveTermAnalysis.Decompose"/>: its factor part is a lone sum), whose
    /// coefficient only the binary factoring rules compare with another term's. By type tests only.
    /// </summary>
    /// <param name="term">A collected term of a coefficient.</param>
    /// <returns><see langword="true"/> for such a product.</returns>
    private static bool IsCoefficientTimesSum(Expression term)
        => term is BinaryExpression { NodeType: ExpressionType.Multiply } product
            && ((product.Left is ConstantExpression && IsTransparentAdditiveNode(product.Right)) || (product.Right is ConstantExpression && IsTransparentAdditiveNode(product.Left)))
            && IsTransparentOrdinaryBinary(product);

    /// <summary>
    /// Whether an integer power of a call is a factorable factor (mission M2, phase B, <see cref="IsFactorableFactor"/>): an ordinary
    /// <see cref="double"/> power, by an integer constant of at least <c>2</c> and at most 2^53, of a factorable call
    /// (<see cref="IsFactorableCall"/>), which counts as the one call a factorable term may hold. The admission is widened by that shape
    /// only, the multiplicity the global factoring reads (<see cref="IsFactoringBase"/>): <c>Sin(x) ** 2 + Sin(x)</c> is factorable,
    /// <c>Sin(x) * Sin(y) + Sin(x)</c> (two calls in a term) stays refused.
    /// </summary>
    /// <param name="power">The power node.</param>
    /// <param name="powered">Its base, a call.</param>
    /// <param name="exponent">Its exponent.</param>
    /// <param name="type">The type of the chain.</param>
    /// <param name="calls">The number of calls met in the term so far; incremented for this one.</param>
    /// <returns><see langword="true"/> for such a power, while <see cref="AtomicBaseMultiplicityDisabled"/> and <see cref="PowerFactoringDisabled"/> are off.</returns>
    /// <remarks>Type tests first, then the exponent's value, the operator and the call (whose provenance it checks before reading its method).</remarks>
    private static bool IsFactorableCallPower(BinaryExpression power, MethodCallExpression powered, ConstantExpression exponent, Type type, ref int calls)
    {
        if (t_atomicBaseMultiplicityDisabled
            || t_powerFactoringDisabled
            || !ReferenceEquals(power.Type, type)
            || !ReferenceEquals(type, typeof(double))
            || !TryGetIntegerExponent(exponent, out long value)
            || value < 2
            || !IsOrdinaryBinaryArithmetic(power)
            || ++calls > 1
            || !IsFactorableCall(powered, type))
        {
            return false;
        }

        // The squares of the identity sin² + cos² = 1 (AdditionOfCos2andSin2Number), recorded for IsFactorableChain; the name is read only
        // once IsFactorableCall checked the provenance and the declaring type (Math or double).
        if (value == 2)
        {
            t_trigonometricSquares |= powered.Method.Name switch
            {
                nameof(Math.Sin) => SineSquare,
                nameof(Math.Cos) => CosineSquare,
                _ => 0,
            };
        }

        return true;
    }

    /// <summary>The bit of <see cref="t_trigonometricSquares"/> for a square of a sine.</summary>
    private const int SineSquare = 1;

    /// <summary>The bit of <see cref="t_trigonometricSquares"/> for a square of a cosine.</summary>
    private const int CosineSquare = 2;

    /// <summary>Both bits of <see cref="t_trigonometricSquares"/>: a chain where the identity <c>sin² + cos² = 1</c> may apply.</summary>
    private const int BothTrigonometricSquares = SineSquare | CosineSquare;

    /// <summary>
    /// The squares of a sine and of a cosine met by the walk of <see cref="IsFactorableChain"/> running on this thread (mission M2, phase B):
    /// a chain holding both is refused, as before the call powers were admitted, so that the identity <c>sin² + cos² = 1</c> keeps applying
    /// level by level, whatever their arguments. Saved, cleared and restored by <see cref="IsFactorableChain"/>.
    /// </summary>
    [ThreadStatic]
    private static int t_trigonometricSquares;

    /// <summary>
    /// The factor <c>base ** exponent</c> of the global factoring: the base itself for <c>1</c> (<see cref="PowerOfParameter"/> for a
    /// parameter, an ordinary <see cref="double"/> power of an atomic base otherwise, mission M2 phase B).
    /// </summary>
    /// <param name="base">A base of <see cref="IsFactoringBase"/>.</param>
    /// <param name="exponent">A positive exponent.</param>
    /// <returns>The factor.</returns>
    /// <exception cref="InvalidOperationException">The exponent is not in <c>[1, 2^53]</c> (R13, never reached by the callers).</exception>
    private static Expression PowerOfBase(Expression @base, long exponent)
    {
        if (@base is ParameterExpression parameter) return PowerOfParameter(parameter, exponent);

        // Mission M2b (A3): the power of an inverse base 1 / d is the inverse of the power, 1 / d ** k, the factor the expansion reads.
        if (exponent > 1 && IsInverseBaseNode(@base, out BinaryExpression? inverse)) return Expression.Divide(inverse.Left, PowerOfBase(inverse.Right, exponent));
        if (exponent < 1 || exponent > MultiplicativeMaxExponent) throw new InvalidOperationException($"The exponent {exponent} of a rebuilt power is outside [1, 2^53].");
        return exponent == 1 ? @base : Expression.Power(@base, Expression.Constant((double)exponent));
    }
}
